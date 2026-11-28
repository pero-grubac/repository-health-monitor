<script lang="ts">
	import { createQuery, keepPreviousData } from '@tanstack/svelte-query';
	import { ChevronLeft, ChevronRight, Download } from 'lucide-svelte';
	import { getReport } from '#lib/api/admin.ts';
	import type { ReportKind, ReportMover } from '#lib/api/types.ts';
	import { VISIBILITY_META } from '#lib/adminRepos.ts';
	import { KINDS, averageHint, changeTone, periodTitle, periodWord, reportCsvUrl, reportVisibility } from '#lib/reports.ts';
	import { STATUS_META } from '#lib/status.ts';
	import ChangeIndicator from '#lib/components/ChangeIndicator.svelte';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatTile from '#lib/components/StatTile.svelte';

	let kind = $state<ReportKind>('Week');
	/** A day inside the period shown; null is the current one. */
	let date = $state<string | null>(null);

	const query = createQuery(() => ({
		queryKey: ['admin', 'reports', kind, date],
		queryFn: ({ signal }) => getReport(kind, date, signal),
		staleTime: 30_000,
		placeholderData: keepPreviousData
	}));

	const report = $derived(query.data);
	const word = $derived(periodWord(kind));

	function pickKind(next: ReportKind) {
		kind = next;
		date = null;
	}
</script>

<svelte:head><title>Reports · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<header class="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
		<div>
			<h1 class="font-mono text-2xl font-bold">Reports</h1>
			<p class="mt-1 max-w-xl text-sm text-muted">
				How the repositories did over a week or a month. Scores are the last scan of the period, compared with the last scan before it.
			</p>
		</div>

		<div class="inline-flex self-start overflow-hidden rounded-lg border border-line-2" role="group" aria-label="Report length">
			{#each KINDS as option (option.kind)}
				<button
					type="button"
					aria-pressed={kind === option.kind}
					onclick={() => pickKind(option.kind)}
					class="cursor-pointer px-3.5 py-1.5 text-sm font-medium transition-colors {kind === option.kind ? 'bg-accent/10 text-accent' : 'text-muted hover:text-fg'}"
				>
					{option.label}
				</button>
			{/each}
		</div>
	</header>

	{#if query.isError}
		<div class="mt-6"><ErrorState title="Could not load the report" message={query.error.message} onretry={() => query.refetch()} /></div>
	{:else if query.isPending || !report}
		<div class="mt-6 space-y-4">
			<Skeleton class="h-11 rounded-xl" />
			<div class="grid grid-cols-2 gap-3 lg:grid-cols-5">{#each { length: 5 } as _, i (i)}<Skeleton class="h-[116px] rounded-xl" />{/each}</div>
			<Skeleton class="h-64 rounded-xl" />
		</div>
	{:else}
		<div class={query.isPlaceholderData ? 'opacity-60 transition-opacity' : 'transition-opacity'} aria-busy={query.isFetching}>
			<div class="mt-6 flex flex-wrap items-center gap-3">
				<div class="flex items-center gap-1">
					<button
						type="button"
						onclick={() => (date = report.previousStart)}
						aria-label="Previous {word}"
						class="cursor-pointer rounded-lg border border-line-2 bg-surface p-2 text-muted transition-colors hover:border-muted hover:text-fg"
					>
						<ChevronLeft class="size-4" aria-hidden="true" />
					</button>
					<h2 class="min-w-40 px-2 text-center font-mono text-sm font-bold" aria-live="polite">{periodTitle(report.period)}</h2>
					<button
						type="button"
						onclick={() => (date = report.nextStart)}
						disabled={report.nextStart === null}
						aria-label="Next {word}"
						class="cursor-pointer rounded-lg border border-line-2 bg-surface p-2 text-muted transition-colors hover:border-muted hover:text-fg disabled:cursor-not-allowed disabled:opacity-40 disabled:hover:border-line-2 disabled:hover:text-muted"
					>
						<ChevronRight class="size-4" aria-hidden="true" />
					</button>
				</div>

				{#if !report.period.isComplete}
					<span class="rounded-full border border-warn/30 bg-warn/10 px-2.5 py-0.5 font-mono text-[11px] font-bold text-warn">In progress</span>
				{/if}
				{#if date !== null}
					<button type="button" onclick={() => (date = null)} class="cursor-pointer text-sm text-accent underline-offset-4 hover:underline">Back to this {word}</button>
				{/if}

				<a
					href={reportCsvUrl(kind, date)}
					download
					class="inline-flex items-center gap-2 rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted sm:ml-auto"
				>
					<Download class="size-4" aria-hidden="true" /> Download CSV
				</a>
			</div>

			<section class="mt-4" aria-label="Summary">
				<dl class="grid grid-cols-2 gap-3 lg:grid-cols-5 [&>:last-child]:col-span-2 lg:[&>:last-child]:col-span-1">
					<StatTile
						label="Average score"
						value={report.averageScore ?? '—'}
						suffix={report.averageScore === null ? '' : '/100'}
						hint={averageHint(report.averageChange, kind)}
						hintTone={changeTone(report.averageChange)}
					/>
					<StatTile label="Scans" value={report.scansCompleted} hint={report.scansCompleted === 0 ? 'No scan finished' : `finished this ${word}`} />
					<StatTile label="Issues opened" value={report.issues.opened} tone={report.issues.opened > 0 ? 'text-warn' : 'text-fg'} />
					<StatTile label="Issues fixed" value={report.issues.closed} tone={report.issues.closed > 0 ? 'text-accent' : 'text-fg'} />
					<StatTile
						label="Open at the end"
						value={report.issues.openAtEnd}
						hint={report.issues.criticalAtEnd > 0 ? `${report.issues.criticalAtEnd} critical` : 'None critical'}
						hintTone={report.issues.criticalAtEnd > 0 ? 'text-danger' : 'text-muted'}
					/>
				</dl>
			</section>

			{#if report.repos.length === 0}
				<div class="mt-6"><EmptyState title="Nothing to report yet" message="No repository is being scanned. Start scanning one on the Visibility page." /></div>
			{:else}
				{#snippet movers(title: string, list: ReportMover[], empty: string, id: string)}
					<section class="min-w-0 rounded-xl border border-line bg-surface p-6" aria-labelledby={id}>
						<h2 {id} class="font-mono text-sm font-bold">{title}</h2>
						{#if list.length === 0}
							<p class="mt-4 text-sm text-muted">{empty}</p>
						{:else}
							<ul class="mt-4 space-y-3">
								{#each list as mover (mover.repositoryId)}
									<li class="flex items-center justify-between gap-3 text-sm">
										<a href="/admin/repositories/{mover.repositoryId}" class="truncate font-mono transition-colors hover:text-accent" title={mover.name}>{mover.name}</a>
										<span class="flex shrink-0 items-center gap-3">
											<span class="text-xs text-muted">now {mover.score}</span>
											<ChangeIndicator change={mover.change} against="last {word}" />
										</span>
									</li>
								{/each}
							</ul>
						{/if}
					</section>
				{/snippet}

				<div class="mt-4 grid gap-4 md:grid-cols-2">
					{@render movers('Improved most', report.improved, `No repository improved this ${word}.`, 'improved-heading')}
					{@render movers('Dropped most', report.declined, `No repository dropped this ${word}.`, 'declined-heading')}
				</div>

				<section class="mt-4 overflow-hidden rounded-xl border border-line bg-surface" aria-labelledby="all-heading">
					<div class="border-b border-line px-5 py-4">
						<h2 id="all-heading" class="font-mono text-sm font-bold">Every repository <span class="ml-1 text-muted">{report.repos.length}</span></h2>
						<p class="mt-1 text-xs text-muted">Best score first. The file you download has the same rows.</p>
					</div>

					<div class="hidden grid-cols-[minmax(0,1fr)_110px_64px_80px_120px] items-center gap-4 border-b border-line px-5 py-3 text-xs font-medium tracking-wider text-muted uppercase md:grid">
						<span>Repository</span><span>Visible to</span><span>Score</span><span>Change</span><span>Open issues</span>
					</div>

					<ul class="divide-y divide-line">
						{#each report.repos as repo (repo.id)}
							{@const visibility = VISIBILITY_META[reportVisibility(repo)]}
							<li class="grid grid-cols-[minmax(0,1fr)_auto_auto] items-center gap-x-4 gap-y-1 px-5 py-3.5 md:grid-cols-[minmax(0,1fr)_110px_64px_80px_120px]">
								<span class="min-w-0">
									<a href="/admin/repositories/{repo.id}" class="block truncate font-mono text-sm font-bold transition-colors hover:text-accent" title={repo.name}>{repo.name}</a>
									<span class="mt-0.5 block text-xs text-muted md:hidden">{visibility.label}{repo.openIssues > 0 ? ` · ${repo.openIssues} open` : ''}</span>
								</span>

								<span class="hidden text-xs text-muted md:block">{visibility.label}</span>

								<span class="text-right font-mono md:text-left {repo.status ? STATUS_META[repo.status].text : 'text-muted'}">
									{#if repo.score === null}<span title="Not scanned by the end of this period">—</span>{:else}{repo.score}{/if}
								</span>

								<span class="text-right md:text-left"><ChangeIndicator change={repo.change} against="last {word}" /></span>

								<span class="hidden text-sm md:block">
									{repo.openIssues}{#if repo.criticalIssues > 0}<span class="text-danger"> · {repo.criticalIssues} critical</span>{/if}
								</span>
							</li>
						{/each}
					</ul>
				</section>
			{/if}
		</div>
	{/if}
</main>
