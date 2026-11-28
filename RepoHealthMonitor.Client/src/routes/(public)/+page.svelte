<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { Search } from 'lucide-svelte';
	import { getPublicRepos } from '#lib/api/public.ts';
	import { formatRelative } from '#lib/format.ts';
	import { countByStatus, filterRepos, type StatusFilter } from '#lib/repos.ts';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import RepoCard from '#lib/components/RepoCard.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatTile from '#lib/components/StatTile.svelte';

	const query = createQuery(() => ({
		queryKey: ['public', 'repos'],
		queryFn: ({ signal }) => getPublicRepos(signal)
	}));

	let search = $state('');
	let status = $state<StatusFilter>('All');

	const summary = $derived(query.data?.summary);
	const repos = $derived(query.data?.repos ?? []);
	const counts = $derived(countByStatus(repos));
	const visible = $derived(filterRepos(repos, search, status));
	const needAttention = $derived(summary ? summary.warning + summary.critical : 0);

	const filters: StatusFilter[] = ['All', 'Passing', 'Warning', 'Critical'];

	function clearFilters() {
		search = '';
		status = 'All';
	}
</script>

<svelte:head>
	<title>RepoHealth · Repository health, scanned weekly</title>
	<meta
		name="description"
		content="Automated health scores for the public repositories of pero-grubac: README, license, tests, CI/CD and activity."
	/>
</svelte:head>

<main>
	<!-- Hero -->
	<section
		style="background: radial-gradient(50% 90% at 25% 0%, color-mix(in srgb, var(--color-accent) 9%, transparent), transparent 75%)"
	>
		<div class="mx-auto max-w-6xl px-4 pt-14 pb-10 sm:px-6 sm:pt-20">
			<p class="font-mono text-xs text-accent">// repo-health-monitor</p>
			<h1 class="mt-3 max-w-2xl text-3xl leading-tight font-bold sm:text-5xl sm:leading-[1.1]">
				Repository health, <span class="text-accent">scanned weekly.</span>
			</h1>
			<p class="mt-4 max-w-xl text-base text-muted">
				Every public repository is checked for a README, a license, tests, CI/CD and recent commits, then scored from 0 to 100.
			</p>
			<p class="mt-6 inline-flex items-center gap-2 rounded-full border border-line bg-surface px-3 py-1.5 text-xs text-muted">
				<span class="size-1.5 rounded-full {summary?.lastScanAt ? 'bg-accent' : 'bg-muted'}" aria-hidden="true"></span>
				{#if query.isPending}
					Loading latest scan…
				{:else if query.isError}
					Scan status unavailable
				{:else if summary?.lastScanAt}
					Last scan {formatRelative(summary.lastScanAt)}
				{:else}
					No scan yet
				{/if}
			</p>
		</div>
	</section>

	<div class="mx-auto max-w-6xl px-4 pb-20 sm:px-6">

		<!-- Stats -->
		<section aria-label="Summary">
			{#if query.isPending}
				<div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
					{#each { length: 4 } as _, i (i)}
						<Skeleton class="h-[104px] rounded-xl" />
					{/each}
				</div>
			{:else if summary && summary.repositoryCount > 0}
				<dl class="grid grid-cols-2 gap-3 lg:grid-cols-4">
					<StatTile label="Repositories" value={summary.repositoryCount} />
					<StatTile label="Average score" value={summary.averageScore ?? '—'} suffix={summary.averageScore === null ? '' : '/100'} />
					<StatTile label="Passing" value={summary.passing} tone="text-accent" />
					<StatTile label="Need attention" value={needAttention} tone={needAttention > 0 ? 'text-warn' : 'text-fg'} />
				</dl>
			{/if}
		</section>

		<!-- Repositories -->
		<section class="mt-12" aria-labelledby="repos-heading">
			<h2 id="repos-heading" class="sr-only">Repositories</h2>

			{#if query.isError}
				<ErrorState
					title="Could not load the repositories"
					message={query.error.message}
					onretry={() => query.refetch()}
				/>
			{:else if query.isPending}
				<div class="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
					{#each { length: 6 } as _, i (i)}
						<Skeleton class="h-[196px] rounded-xl" />
					{/each}
				</div>
			{:else if repos.length === 0}
				<EmptyState
					title="No repositories are public yet"
					message="Repositories appear here once the owner makes them visible. Check back soon."
				/>
			{:else}
				<div class="mb-5 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
					<div class="relative sm:w-72">
						<label for="search" class="sr-only">Search repositories</label>
						<Search class="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted" aria-hidden="true" />
						<input
							id="search"
							type="search"
							bind:value={search}
							placeholder="Search repositories"
							class="w-full rounded-lg border border-line-2 bg-surface py-2 pr-3 pl-9 text-sm placeholder:text-muted focus:border-accent focus:outline-none"
						/>
					</div>

					<div class="flex flex-wrap gap-2" role="group" aria-label="Filter by status">
						{#each filters as filter (filter)}
							<button
								type="button"
								aria-pressed={status === filter}
								onclick={() => (status = filter)}
								class="cursor-pointer rounded-full border px-3 py-1 text-xs font-medium transition-colors {status === filter
									? 'border-accent bg-accent/10 text-accent'
									: 'border-line-2 text-muted hover:border-muted hover:text-fg'}"
							>
								{filter}
								<span class="ml-1 font-mono opacity-70">{counts[filter]}</span>
							</button>
						{/each}
					</div>
				</div>

				<p class="sr-only" aria-live="polite">{visible.length} of {repos.length} repositories shown</p>

				{#if visible.length === 0}
					<EmptyState title="Nothing matches" message="No repository matches your search and filter.">
						<button
							type="button"
							onclick={clearFilters}
							class="mt-6 cursor-pointer rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted"
						>
							Clear filters
						</button>
					</EmptyState>
				{:else}
					<ul class="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
						{#each visible as repo (repo.id)}
							<li class="flex min-w-0"><div class="min-w-0 flex-1 [&>a]:h-full"><RepoCard {repo} /></div></li>
						{/each}
					</ul>
				{/if}
			{/if}
		</section>
	</div>
</main>
