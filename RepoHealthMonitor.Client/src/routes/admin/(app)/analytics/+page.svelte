<script lang="ts">
	import { createQuery, keepPreviousData } from '@tanstack/svelte-query';
	import { getAnalytics } from '#lib/api/admin.ts';
	import type { ScorePoint } from '#lib/api/types.ts';
	import { DEFAULT_PERIOD_DAYS, PERIODS, barPercent } from '#lib/analytics.ts';
	import { STATUS_META } from '#lib/status.ts';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import ScoreChart from '#lib/components/ScoreChart.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatTile from '#lib/components/StatTile.svelte';
	import StatusDonut from '#lib/components/StatusDonut.svelte';

	let days = $state(DEFAULT_PERIOD_DAYS);

	const query = createQuery(() => ({
		queryKey: ['admin', 'analytics', days],
		queryFn: ({ signal }) => getAnalytics(days, signal),
		staleTime: 30_000,
		placeholderData: keepPreviousData
	}));

	const data = $derived(query.data);
	const periodLabel = $derived(PERIODS.find((p) => p.days === days)?.label ?? `${days} days`);
	const trend = $derived<ScorePoint[]>((data?.trend ?? []).map((p) => ({ scannedAt: p.at, score: p.averageScore })));
	const change = $derived(data?.averageScoreChange ?? null);

	const changeHint = $derived(
		change === null ? 'Needs two scans to compare' : change === 0 ? `No change over ${periodLabel}` : `${change > 0 ? '+' : ''}${change} over ${periodLabel}`
	);
	const changeTone = $derived(change === null || change === 0 ? 'text-muted' : change > 0 ? 'text-accent' : 'text-danger');
</script>

<svelte:head><title>Analytics · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<header class="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
		<div>
			<h1 class="font-mono text-2xl font-bold">Analytics</h1>
			<p class="mt-1 text-sm text-muted">Trends across all tracked repositories.</p>
		</div>

		<div class="inline-flex self-start overflow-hidden rounded-lg border border-line-2" role="group" aria-label="Period">
			{#each PERIODS as period (period.days)}
				<button
					type="button"
					aria-pressed={days === period.days}
					onclick={() => (days = period.days)}
					class="cursor-pointer px-3.5 py-1.5 text-sm font-medium transition-colors {days === period.days ? 'bg-accent/10 text-accent' : 'text-muted hover:text-fg'}"
				>
					{period.label}
				</button>
			{/each}
		</div>
	</header>

	{#if query.isError}
		<div class="mt-6"><ErrorState title="Could not load the analytics" message={query.error.message} onretry={() => query.refetch()} /></div>
	{:else if query.isPending || !data}
		<div class="mt-6 space-y-4">
			<div class="grid grid-cols-2 gap-3 lg:grid-cols-5">{#each { length: 5 } as _, i (i)}<Skeleton class="h-[116px] rounded-xl" />{/each}</div>
			<Skeleton class="h-[280px] rounded-xl" />
		</div>
	{:else}
		<div class={query.isPlaceholderData ? 'opacity-60 transition-opacity' : 'transition-opacity'} aria-busy={query.isFetching}>
			<section class="mt-6" aria-label="Summary">
				<dl class="grid grid-cols-2 gap-3 lg:grid-cols-5">
					<StatTile label="Average score" value={data.averageScore ?? '—'} suffix={data.averageScore === null ? '' : '/100'} hint={changeHint} hintTone={changeTone} />
					<StatTile label="Scans" value={data.totalScans} hint="in {periodLabel}" />
					<StatTile label="Issues opened" value={data.issuesOpened} tone={data.issuesOpened > 0 ? 'text-warn' : 'text-fg'} />
					<StatTile label="Issues fixed" value={data.issuesClosed} tone={data.issuesClosed > 0 ? 'text-accent' : 'text-fg'} />

					<div class="col-span-2 min-w-0 rounded-xl border border-line bg-surface p-5 lg:col-span-1">
						<dt class="text-xs font-medium tracking-wider text-muted uppercase">Most improved</dt>
						{#if data.mostImproved}
							<dd class="mt-2">
								<a href="/admin/repositories/{data.mostImproved.repositoryId}" class="block truncate font-mono text-lg font-bold transition-colors hover:text-accent" title={data.mostImproved.name}>{data.mostImproved.name}</a>
								<span class="mt-1 block text-xs text-accent">+{data.mostImproved.change} points</span>
							</dd>
						{:else}
							<dd class="mt-2 font-mono text-3xl font-bold text-muted">—</dd>
							<p class="mt-1 text-xs text-muted">No repository improved</p>
						{/if}
					</div>
				</dl>
			</section>

			{#if data.totalScans === 0 && data.repoScores.length === 0}
				<div class="mt-6"><EmptyState title="Nothing to analyse yet" message="Run a scan first. Trends appear once there are results." /></div>
			{:else}
				<div class="mt-4 grid gap-4 lg:grid-cols-[minmax(0,1fr)_380px]">
					<section class="min-w-0 rounded-xl border border-line bg-surface p-6" aria-labelledby="trend-heading">
						<h2 id="trend-heading" class="font-mono text-sm font-bold">Average score per scan</h2>
						<p class="mt-1 text-xs text-muted">Last {periodLabel}</p>
						{#if trend.length === 0}
							<p class="mt-6 text-sm text-muted">No finished scans in this period.</p>
						{:else}
							<div class="mt-4"><ScoreChart points={trend} status={null} color="var(--color-accent)" /></div>
						{/if}
					</section>

					<section class="rounded-xl border border-line bg-surface p-6" aria-labelledby="distribution-heading">
						<h2 id="distribution-heading" class="font-mono text-sm font-bold">Status right now</h2>
						<p class="mt-1 text-xs text-muted">Tracked repositories by health</p>
						<div class="mt-5"><StatusDonut distribution={data.distribution} /></div>
					</section>
				</div>

				<section class="mt-4 rounded-xl border border-line bg-surface p-6" aria-labelledby="scores-heading">
					<h2 id="scores-heading" class="font-mono text-sm font-bold">Score by repository</h2>
					<p class="mt-1 text-xs text-muted">Current score, highest first</p>
					{#if data.repoScores.length === 0}
						<p class="mt-6 text-sm text-muted">No repository has been scored yet.</p>
					{:else}
						<ul class="mt-5 space-y-2.5">
							{#each data.repoScores as repo (repo.id)}
								<li class="grid grid-cols-[minmax(0,9rem)_minmax(0,1fr)_2.25rem] items-center gap-3 text-sm sm:grid-cols-[minmax(0,14rem)_minmax(0,1fr)_2.25rem]">
									<a href="/admin/repositories/{repo.id}" class="truncate font-mono transition-colors hover:text-accent" title={repo.name}>{repo.name}</a>
									<span class="h-2.5 overflow-hidden rounded-full bg-line" role="img" aria-label="{repo.score} out of 100, {STATUS_META[repo.status].label}">
										<span class="block h-full rounded-full {STATUS_META[repo.status].dot}" style:width="{barPercent(repo.score, 100)}%"></span>
									</span>
									<span class="text-right font-mono {STATUS_META[repo.status].text}">{repo.score}</span>
								</li>
							{/each}
						</ul>
					{/if}
				</section>
			{/if}
		</div>
	{/if}
</main>
