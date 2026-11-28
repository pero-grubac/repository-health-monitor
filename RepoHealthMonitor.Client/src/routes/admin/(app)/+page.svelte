<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { getAdminRepos, getAnalytics, getScans } from '#lib/api/admin.ts';
	import type { ScorePoint } from '#lib/api/types.ts';
	import { needingAttention } from '#lib/adminRepos.ts';
	import { formatRelative } from '#lib/format.ts';
	import { SCAN_STATUS_META } from '#lib/status.ts';
	import ChangeIndicator from '#lib/components/ChangeIndicator.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import RunScanControl from '#lib/components/RunScanControl.svelte';
	import ScoreChart from '#lib/components/ScoreChart.svelte';
	import ScoreRing from '#lib/components/ScoreRing.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatTile from '#lib/components/StatTile.svelte';

	const STALE = 30_000;

	const repos = createQuery(() => ({
		queryKey: ['admin', 'repos'],
		queryFn: ({ signal }) => getAdminRepos(signal),
		staleTime: STALE
	}));
	const scans = createQuery(() => ({
		queryKey: ['admin', 'scans', 5],
		queryFn: ({ signal }) => getScans(5, signal),
		staleTime: STALE
	}));
	const analytics = createQuery(() => ({
		queryKey: ['admin', 'analytics', 56],
		queryFn: ({ signal }) => getAnalytics(56, signal),
		staleTime: STALE
	}));

	const summary = $derived(repos.data?.summary);
	const latestScan = $derived(scans.data?.[0]);
	const attention = $derived(needingAttention(repos.data?.repos ?? [], 5));
	const trend = $derived<ScorePoint[]>(
		(analytics.data?.trend ?? []).map((p) => ({ scannedAt: p.at, score: p.averageScore }))
	);

	const needAttention = $derived(summary ? summary.warning + summary.critical : 0);
	const changeHint = $derived.by(() => {
		const change = latestScan?.averageChange;
		if (change === null || change === undefined) return null;
		return change === 0 ? 'No change since the previous scan' : `${change > 0 ? '+' : ''}${change} since the previous scan`;
	});

	// Public, friends-only, hidden and private repositories as parts of the tracked total.
	// Private ones only get a row when there are any.
	const visibilityParts = $derived(
		summary
			? [
					{ label: 'Public', count: summary.public, bar: 'bg-accent' },
					{ label: 'Friends only', count: summary.friendsOnly, bar: 'bg-info' },
					{ label: 'Hidden', count: summary.hidden, bar: 'bg-line-2' },
					...(summary.private > 0 ? [{ label: 'Private', count: summary.private, bar: 'bg-[#a78bfa]' }] : [])
				]
			: []
	);
</script>

<svelte:head><title>Dashboard · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<header class="flex flex-col gap-4 sm:flex-row sm:items-end sm:justify-between">
		<div>
			<h1 class="font-mono text-2xl font-bold">Dashboard</h1>
			<p class="mt-1 text-sm text-muted">
				{#if summary?.lastScanAt}
					Last scan {formatRelative(summary.lastScanAt)}.
				{:else if repos.isPending}
					Loading…
				{:else}
					No scan has run yet.
				{/if}
			</p>
		</div>

		<RunScanControl />
	</header>

	{#if repos.isError}
		<div class="mt-4">
			<ErrorState title="Could not load the dashboard" message={repos.error.message} onretry={() => repos.refetch()} />
		</div>
	{:else}
		<section aria-label="Summary" class="mt-2">
			{#if repos.isPending || !summary}
				<div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
					{#each { length: 4 } as _, i (i)}<Skeleton class="h-[116px] rounded-xl" />{/each}
				</div>
			{:else}
				<dl class="grid grid-cols-2 gap-3 lg:grid-cols-4">
					<StatTile
						label="Repositories"
						value={summary.tracked}
						hint={summary.total > summary.tracked ? `${summary.total - summary.tracked} not tracked` : 'All tracked'}
					/>
					<StatTile
						label="Average score"
						value={summary.averageScore ?? '—'}
						suffix={summary.averageScore === null ? '' : '/100'}
						hint={changeHint}
						hintTone={(latestScan?.averageChange ?? 0) > 0 ? 'text-accent' : (latestScan?.averageChange ?? 0) < 0 ? 'text-danger' : 'text-muted'}
					/>
					<StatTile label="Open issues" value={summary.openIssues} tone={summary.openIssues > 0 ? 'text-warn' : 'text-fg'} />
					<StatTile
						label="Need attention"
						value={needAttention}
						tone={needAttention > 0 ? 'text-warn' : 'text-accent'}
						hint={summary.critical > 0 ? `${summary.critical} critical` : 'None critical'}
						hintTone={summary.critical > 0 ? 'text-danger' : 'text-muted'}
					/>
				</dl>
			{/if}
		</section>

		<div class="mt-4 grid gap-4 lg:grid-cols-[minmax(0,1fr)_320px]">
			<section class="min-w-0 rounded-xl border border-line bg-surface p-6" aria-labelledby="trend-heading">
				<h2 id="trend-heading" class="font-mono text-sm font-bold">Average score</h2>
				<p class="mt-1 text-xs text-muted">One point per scan, last 8 weeks</p>
				{#if analytics.isPending}
					<Skeleton class="mt-4 h-[180px]" />
				{:else if trend.length === 0}
					<p class="mt-6 text-sm text-muted">No scans in this period yet.</p>
				{:else}
					<div class="mt-4"><ScoreChart points={trend} status={null} color="var(--color-accent)" /></div>
				{/if}
			</section>

			<section class="rounded-xl border border-line bg-surface p-6" aria-labelledby="scan-heading">
				<h2 id="scan-heading" class="font-mono text-sm font-bold">Latest scan</h2>
				{#if scans.isPending}
					<div class="mt-4 space-y-3"><Skeleton class="h-5 w-24" /><Skeleton class="h-4 w-full" /><Skeleton class="h-4 w-3/4" /></div>
				{:else if !latestScan}
					<p class="mt-4 text-sm text-muted">Nothing yet. Press “Run scan” to start the first one.</p>
				{:else}
					{@const meta = SCAN_STATUS_META[latestScan.status]}
					<p class="mt-4">
						<span class="inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 font-mono text-[11px] font-bold {meta.badge}">
							<span class="size-1.5 rounded-full {meta.dot}" aria-hidden="true"></span>{meta.label}
						</span>
					</p>
					<dl class="mt-4 space-y-2 text-sm">
						<div class="flex justify-between gap-4"><dt class="text-muted">Started</dt><dd>{formatRelative(latestScan.startedAt)}</dd></div>
						<div class="flex justify-between gap-4"><dt class="text-muted">Trigger</dt><dd>{latestScan.trigger === 'Manual' ? 'By you' : 'Scheduled'}</dd></div>
						<div class="flex justify-between gap-4"><dt class="text-muted">Scanned</dt><dd class="font-mono">{latestScan.repositoriesScanned}{latestScan.repositoriesFailed > 0 ? ` (+${latestScan.repositoriesFailed} failed)` : ''}</dd></div>
						{#if latestScan.seconds !== null}
							<div class="flex justify-between gap-4"><dt class="text-muted">Took</dt><dd class="font-mono">{latestScan.seconds}s</dd></div>
						{/if}
						<div class="flex justify-between gap-4"><dt class="text-muted">Average</dt><dd class="flex items-center gap-2 font-mono">{latestScan.averageScore ?? '—'} <ChangeIndicator change={latestScan.averageChange} /></dd></div>
					</dl>
					{#if latestScan.errorMessage}
						<p class="mt-3 text-xs text-danger">{latestScan.errorMessage}</p>
					{/if}
				{/if}
			</section>
		</div>

		<div class="mt-4 grid gap-4 lg:grid-cols-[minmax(0,1fr)_320px]">
			<section class="min-w-0 rounded-xl border border-line bg-surface p-6" aria-labelledby="attention-heading">
				<div class="flex items-baseline justify-between gap-4">
					<h2 id="attention-heading" class="font-mono text-sm font-bold">Needs attention</h2>
					<a href="/admin/repositories" class="text-xs text-muted transition-colors hover:text-fg">All repositories</a>
				</div>

				{#if repos.isPending}
					<div class="mt-4 space-y-3">{#each { length: 5 } as _, i (i)}<Skeleton class="h-10" />{/each}</div>
				{:else if attention.length === 0}
					<p class="mt-4 text-sm text-muted">No scored repositories yet.</p>
				{:else}
					<ul class="mt-4 divide-y divide-line">
						{#each attention as repo (repo.id)}
							<li>
								<a
									href="/admin/repositories/{repo.id}"
									class="-mx-2 flex items-center gap-4 rounded-lg px-2 py-3 transition-colors hover:bg-surface-2"
								>
									<ScoreRing score={repo.score} status={repo.status} size={40} stroke={4} />
									<span class="min-w-0 flex-1">
										<span class="block truncate font-mono text-sm font-bold">{repo.name}</span>
										<span class="block text-xs {repo.openIssues > 0 ? 'text-warn' : 'text-muted'}">
											{repo.openIssues === 0 ? 'No open issues' : `${repo.openIssues} open ${repo.openIssues === 1 ? 'issue' : 'issues'}`}
										</span>
									</span>
									<ChangeIndicator change={repo.scoreChange} />
								</a>
							</li>
						{/each}
					</ul>
				{/if}
			</section>

			<section class="rounded-xl border border-line bg-surface p-6" aria-labelledby="visibility-heading">
				<h2 id="visibility-heading" class="font-mono text-sm font-bold">Who can see what</h2>
				<p class="mt-1 text-xs text-muted">Tracked repositories by audience</p>

				{#if repos.isPending || !summary}
					<Skeleton class="mt-5 h-3" />
				{:else if summary.tracked === 0}
					<p class="mt-4 text-sm text-muted">No tracked repositories.</p>
				{:else}
					<div class="mt-5 flex h-3 overflow-hidden rounded-full bg-line" role="img" aria-label="Public {summary.public}, friends only {summary.friendsOnly}, hidden {summary.hidden}{summary.private > 0 ? `, private ${summary.private}` : ''}">
						{#each visibilityParts as part (part.label)}
							<div class={part.bar} style:width="{(part.count / summary.tracked) * 100}%"></div>
						{/each}
					</div>
					<ul class="mt-5 space-y-2 text-sm">
						{#each visibilityParts as part (part.label)}
							<li class="flex items-center justify-between gap-4">
								<span class="flex items-center gap-2"><span class="size-2.5 rounded-full {part.bar}" aria-hidden="true"></span>{part.label}</span>
								<span class="font-mono">{part.count}</span>
							</li>
						{/each}
					</ul>
				{/if}
			</section>
		</div>
	{/if}
</main>
