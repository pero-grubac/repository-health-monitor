<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { ChevronDown } from 'lucide-svelte';
	import { getScan } from '#lib/api/admin.ts';
	import type { ScanRun } from '#lib/api/types.ts';
	import { formatDateTime, formatRelative } from '#lib/format.ts';
	import { sortResults, summarizeResults } from '#lib/scans.ts';
	import { SCAN_STATUS_META } from '#lib/status.ts';
	import ChangeIndicator from './ChangeIndicator.svelte';
	import ErrorState from './ErrorState.svelte';
	import Skeleton from './Skeleton.svelte';
	import StatusBadge from './StatusBadge.svelte';

	let { run }: { run: ScanRun } = $props();

	let expanded = $state(false);

	// The per-repository breakdown is only fetched when the row is opened.
	const detail = createQuery(() => ({
		queryKey: ['admin', 'scan', run.id],
		queryFn: ({ signal }) => getScan(run.id, signal),
		enabled: expanded,
		staleTime: 5 * 60_000
	}));

	const meta = $derived(SCAN_STATUS_META[run.status]);
	const results = $derived(detail.data ? sortResults(detail.data.results) : []);
	const story = $derived(detail.data ? summarizeResults(detail.data.results) : null);
	const panelId = $derived(`scan-${run.id}-details`);
</script>

<li>
	<button
		type="button"
		aria-expanded={expanded}
		aria-controls={panelId}
		onclick={() => (expanded = !expanded)}
		class="grid w-full cursor-pointer grid-cols-[minmax(0,1fr)_auto] items-center gap-x-4 gap-y-2 px-5 py-4 text-left transition-colors hover:bg-surface-2 md:grid-cols-[110px_minmax(0,1fr)_120px_90px_110px_auto]"
	>
		<span class="inline-flex w-fit items-center gap-1.5 rounded-full border px-2.5 py-0.5 font-mono text-[11px] font-bold {meta.badge}">
			<span class="size-1.5 rounded-full {meta.dot}" aria-hidden="true"></span>{meta.label}
		</span>

		<span class="col-start-1 min-w-0 md:col-start-auto">
			<span class="block text-sm font-medium">{formatDateTime(run.startedAt)}</span>
			<span class="block text-xs text-muted">
				{formatRelative(run.startedAt)} · {run.trigger === 'Manual' ? 'started by you' : 'scheduled'}
			</span>
		</span>

		<span class="hidden text-sm md:block">
			<span class="font-mono">{run.repositoriesScanned}</span> scanned{#if run.repositoriesFailed > 0}<span class="text-danger"> · {run.repositoriesFailed} failed</span>{/if}
		</span>
		<span class="hidden font-mono text-sm text-muted md:block">{run.seconds === null ? '—' : `${run.seconds}s`}</span>
		<span class="hidden items-center gap-2 font-mono text-sm md:flex">{run.averageScore ?? '—'} <ChangeIndicator change={run.averageChange} /></span>

		<ChevronDown class="col-start-2 row-start-1 size-4 shrink-0 text-muted transition-transform md:col-start-auto md:row-start-auto {expanded ? 'rotate-180' : ''}" aria-hidden="true" />

		<!-- The same figures on phones, where there is no room for columns -->
		<span class="col-span-2 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-muted md:hidden">
			<span><span class="font-mono text-fg">{run.repositoriesScanned}</span> scanned</span>
			{#if run.repositoriesFailed > 0}<span class="text-danger">{run.repositoriesFailed} failed</span>{/if}
			{#if run.seconds !== null}<span>{run.seconds}s</span>{/if}
			<span class="flex items-center gap-2">average <span class="font-mono text-fg">{run.averageScore ?? '—'}</span> <ChangeIndicator change={run.averageChange} /></span>
		</span>
	</button>

	{#if expanded}
		<div id={panelId} class="border-t border-line bg-bg/40 px-5 py-5">
			{#if run.errorMessage}
				<p class="mb-4 rounded-lg border border-danger/30 bg-danger/5 px-3 py-2 text-sm text-danger" role="alert">{run.errorMessage}</p>
			{/if}

			{#if detail.isError}
				<ErrorState title="Could not load this scan" message={detail.error.message} onretry={() => detail.refetch()} />
			{:else if detail.isPending}
				<div class="space-y-2">{#each { length: 6 } as _, i (i)}<Skeleton class="h-9" />{/each}</div>
			{:else if results.length === 0}
				<p class="text-sm text-muted">No repositories were scanned in this run.</p>
			{:else}
				{#if story}
					<p class="mb-4 text-sm text-muted">
						{#if story.first === results.length}
							First scan of {story.first} repositories.
						{:else}
							<span class="text-accent">{story.improved} improved</span>,
							<span class={story.dropped > 0 ? 'text-danger' : ''}>{story.dropped} dropped</span>,
							{story.unchanged} unchanged.
						{/if}
						{story.issuesOpened} {story.issuesOpened === 1 ? 'issue' : 'issues'} opened, {story.issuesClosed} fixed.
					</p>
				{/if}

				<div class="overflow-hidden rounded-lg border border-line">
					<div class="hidden grid-cols-[minmax(0,1fr)_60px_110px_70px_70px_70px] items-center gap-4 border-b border-line bg-surface px-4 py-2 text-xs font-medium tracking-wider text-muted uppercase sm:grid">
						<span>Repository</span><span>Score</span><span>Status</span><span>Change</span><span>Opened</span><span>Fixed</span>
					</div>
					<ul class="divide-y divide-line bg-surface">
						{#each results as result (result.repositoryId)}
							<li class="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-x-4 gap-y-1 px-4 py-2.5 text-sm sm:grid-cols-[minmax(0,1fr)_60px_110px_70px_70px_70px]">
								<a href="/admin/repositories/{result.repositoryId}" class="min-w-0 truncate font-mono font-bold transition-colors hover:text-accent" title={result.repositoryName}>{result.repositoryName}</a>
								<span class="font-mono sm:order-none">{result.score}</span>
								<span class="hidden sm:block"><StatusBadge status={result.status} /></span>
								<span><ChangeIndicator change={result.change} /></span>
								<span class="hidden font-mono sm:block {result.issuesOpened > 0 ? 'text-warn' : 'text-muted'}">{result.issuesOpened}</span>
								<span class="hidden font-mono sm:block {result.issuesClosed > 0 ? 'text-accent' : 'text-muted'}">{result.issuesClosed}</span>
							</li>
						{/each}
					</ul>
				</div>
			{/if}
		</div>
	{/if}
</li>
