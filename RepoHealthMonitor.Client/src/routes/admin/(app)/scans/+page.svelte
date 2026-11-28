<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { getScans } from '#lib/api/admin.ts';
	import type { ScorePoint } from '#lib/api/types.ts';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import RunScanControl from '#lib/components/RunScanControl.svelte';
	import ScanRunRow from '#lib/components/ScanRunRow.svelte';
	import ScoreChart from '#lib/components/ScoreChart.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';

	const LIMIT = 30;

	const scans = createQuery(() => ({
		queryKey: ['admin', 'scans', LIMIT],
		queryFn: ({ signal }) => getScans(LIMIT, signal),
		staleTime: 30_000
	}));

	const runs = $derived(scans.data ?? []);

	// The API lists newest first; a chart reads oldest to newest. Only finished runs have an average.
	const trend = $derived<ScorePoint[]>(
		runs
			.filter((r) => r.status === 'Completed' && r.averageScore !== null)
			.map((r) => ({ scannedAt: r.startedAt, score: r.averageScore! }))
			.reverse()
	);
</script>

<svelte:head><title>Scan history · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<header class="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
		<div>
			<h1 class="font-mono text-2xl font-bold">Scan history</h1>
			<p class="mt-1 text-sm text-muted">Every scan, newest first. Open one to see what changed.</p>
		</div>
		<RunScanControl />
	</header>

	{#if scans.isError}
		<div class="mt-6"><ErrorState title="Could not load the scan history" message={scans.error.message} onretry={() => scans.refetch()} /></div>
	{:else if scans.isPending}
		<div class="mt-6 space-y-3"><Skeleton class="h-[240px] rounded-xl" />{#each { length: 5 } as _, i (i)}<Skeleton class="h-16 rounded-xl" />{/each}</div>
	{:else if runs.length === 0}
		<div class="mt-6"><EmptyState title="No scans yet" message="Press “Run scan” to scan your repositories for the first time." /></div>
	{:else}
		<section class="mt-6 rounded-xl border border-line bg-surface p-6" aria-labelledby="trend-heading">
			<h2 id="trend-heading" class="font-mono text-sm font-bold">Average score per scan</h2>
			<p class="mt-1 text-xs text-muted">The last {trend.length} finished {trend.length === 1 ? 'scan' : 'scans'}</p>
			<div class="mt-4"><ScoreChart points={trend} status={null} color="var(--color-accent)" /></div>
		</section>

		<section class="mt-4" aria-label="Scans">
			<div class="hidden grid-cols-[110px_minmax(0,1fr)_120px_90px_110px_auto] items-center gap-x-4 px-5 pb-2 text-xs font-medium tracking-wider text-muted uppercase md:grid">
				<span>Status</span><span>Started</span><span>Scanned</span><span>Took</span><span>Average</span><span class="w-4"></span>
			</div>
			<ul class="divide-y divide-line overflow-hidden rounded-xl border border-line bg-surface">
				{#each runs as run (run.id)}
					<ScanRunRow {run} />
				{/each}
			</ul>
		</section>
	{/if}
</main>
