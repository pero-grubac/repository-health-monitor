<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { LoaderCircle, Play } from 'lucide-svelte';
	import { getScan, getScans, startScan } from '#lib/api/admin.ts';
	import { queryClient } from '#lib/query.ts';
	import { ScanRunner } from '#lib/scan.svelte.ts';

	// Starting, following and refreshing after a scan. When it ends, everything admin-side is refetched.
	const runner = new ScanRunner(
		{ start: startScan, get: (id) => getScan(id), latest: async () => (await getScans(1))[0] ?? null },
		() => queryClient.invalidateQueries({ queryKey: ['admin'] })
	);

	const latest = createQuery(() => ({
		queryKey: ['admin', 'scans', 'latest'],
		queryFn: async ({ signal }) => (await getScans(1, signal))[0] ?? null,
		staleTime: 30_000
	}));

	// A scan started elsewhere (the weekly schedule, or another tab) is followed too. Once per run.
	let followedRunId = 0;
	$effect(() => {
		const run = latest.data;
		if (run?.status === 'Running' && run.id !== followedRunId && !runner.running) {
			followedRunId = run.id;
			runner.attach(run.id);
		}
	});
</script>

<div class="flex shrink-0 flex-col items-stretch gap-2 sm:items-end">
	<button
		type="button"
		onclick={() => runner.start()}
		disabled={runner.running}
		class="inline-flex cursor-pointer items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-bold whitespace-nowrap text-black transition-opacity hover:opacity-90 disabled:cursor-progress disabled:opacity-70"
	>
		{#if runner.running}
			<LoaderCircle class="size-4 animate-spin" aria-hidden="true" />
			Scanning{runner.done > 0 ? `… ${runner.done} done` : '…'}
		{:else}
			<Play class="size-4" aria-hidden="true" /> Run scan
		{/if}
	</button>

	<div class="min-h-5 text-sm sm:text-right" aria-live="polite">
		{#if runner.error}
			<p class="text-danger" role="alert">{runner.error}</p>
		{:else if runner.result?.status === 'Completed'}
			<p class="text-accent">
				Scan finished: {runner.result.repositoriesScanned} scanned{runner.result.repositoriesFailed > 0
					? `, ${runner.result.repositoriesFailed} could not be scanned`
					: ''}.
			</p>
		{/if}
	</div>
</div>
