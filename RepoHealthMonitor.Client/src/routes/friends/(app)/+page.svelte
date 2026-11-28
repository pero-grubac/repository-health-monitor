<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { Search } from 'lucide-svelte';
	import { goto } from '$app/navigation';
	import { ApiError } from '#lib/api/client.ts';
	import { getFriendRepos } from '#lib/api/friend.ts';
	import { formatRelative } from '#lib/format.ts';
	import { countByStatus, filterRepos, type StatusFilter } from '#lib/repos.ts';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import RepoCard from '#lib/components/RepoCard.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatTile from '#lib/components/StatTile.svelte';

	let { data } = $props();

	const query = createQuery(() => ({
		queryKey: ['friend', 'repos'],
		queryFn: ({ signal }) => getFriendRepos(signal)
	}));

	// Access can end while the page is open (the passcode expired or was revoked).
	$effect(() => {
		if (query.error instanceof ApiError && query.error.status === 401) goto('/friends/login?expired=1');
	});

	let search = $state('');
	let status = $state<StatusFilter>('All');

	const summary = $derived(query.data?.summary);
	const repos = $derived(query.data?.repos ?? []);
	const counts = $derived(countByStatus(repos));
	const visible = $derived(filterRepos(repos, search, status));
	const filters: StatusFilter[] = ['All', 'Passing', 'Warning', 'Critical'];

	function clearFilters() {
		search = '';
		status = 'All';
	}
</script>

<svelte:head><title>Friend view · RepoHealth</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 pt-10 pb-20 sm:px-6">
	<p class="font-mono text-xs text-accent">// full breakdown</p>
	<h1 class="mt-3 text-3xl font-bold sm:text-4xl">
		Welcome{data.session.role === 'friend' ? `, ${data.session.name}` : ''}.
	</h1>
	<p class="mt-3 max-w-xl text-muted">
		You can see every check, open issue and score trend. Open a repository for the details.
		{#if summary?.lastScanAt}
			<span class="whitespace-nowrap">Last scan {formatRelative(summary.lastScanAt)}.</span>
		{/if}
	</p>

	<section class="mt-8" aria-label="Summary">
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
				<StatTile label="Open issues" value={summary.openIssues} tone={summary.openIssues > 0 ? 'text-warn' : 'text-fg'} />
			</dl>
		{/if}
	</section>

	<section class="mt-12" aria-labelledby="repos-heading">
		<h2 id="repos-heading" class="sr-only">Repositories</h2>

		{#if query.isError && !(query.error instanceof ApiError && query.error.status === 401)}
			<ErrorState title="Could not load the repositories" message={query.error.message} onretry={() => query.refetch()} />
		{:else if query.isPending || query.isError}
			<div class="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
				{#each { length: 6 } as _, i (i)}
					<Skeleton class="h-[196px] rounded-xl" />
				{/each}
			</div>
		{:else if repos.length === 0}
			<EmptyState title="Nothing to show yet" message="No repositories have been shared with you yet." />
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
						<li class="flex min-w-0">
							<div class="min-w-0 flex-1 [&>a]:h-full"><RepoCard {repo} href="/friends/repos/{repo.id}" /></div>
						</li>
					{/each}
				</ul>
			{/if}
		{/if}
	</section>
</main>
