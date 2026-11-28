<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { Search } from 'lucide-svelte';
	import { getAdminRepos } from '#lib/api/admin.ts';
	import {
		SORT_LABELS,
		VISIBILITY_META,
		countByVisibility,
		filterAdminRepos,
		sortAdminRepos,
		type SortKey,
		type VisibilityFilter
	} from '#lib/adminRepos.ts';
	import { formatRelative, languageColor } from '#lib/format.ts';
	import { countByStatus, type StatusFilter } from '#lib/repos.ts';
	import ChangeIndicator from '#lib/components/ChangeIndicator.svelte';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import ScoreRing from '#lib/components/ScoreRing.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatusBadge from '#lib/components/StatusBadge.svelte';
	import VisibilityBadge from '#lib/components/VisibilityBadge.svelte';

	const query = createQuery(() => ({
		queryKey: ['admin', 'repos'],
		queryFn: ({ signal }) => getAdminRepos(signal),
		staleTime: 30_000
	}));

	let search = $state('');
	let status = $state<StatusFilter>('All');
	let visibility = $state<VisibilityFilter>('All');
	// Lowest scores first: this page is for finding what needs work.
	let sort = $state<SortKey>('score-asc');

	const repos = $derived(query.data?.repos ?? []);
	const statusCounts = $derived(countByStatus(repos));
	const visibilityCounts = $derived(countByVisibility(repos));
	const shown = $derived(sortAdminRepos(filterAdminRepos(repos, { query: search, status, visibility }), sort));

	const statusFilters: StatusFilter[] = ['All', 'Passing', 'Warning', 'Critical'];
	const visibilityFilters: VisibilityFilter[] = ['All', 'public', 'friends', 'hidden', 'untracked'];
	const visibilityLabel = (f: VisibilityFilter) => (f === 'All' ? 'All' : VISIBILITY_META[f].label);

	function clearFilters() {
		search = '';
		status = 'All';
		visibility = 'All';
	}

	const chip = (active: boolean) =>
		`cursor-pointer rounded-full border px-3 py-1 text-xs font-medium transition-colors ${
			active ? 'border-accent bg-accent/10 text-accent' : 'border-line-2 text-muted hover:border-muted hover:text-fg'
		}`;
</script>

<svelte:head><title>Repositories · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<header>
		<h1 class="font-mono text-2xl font-bold">Repositories</h1>
		<p class="mt-1 text-sm text-muted">
			{#if query.data}
				{query.data.summary.total} on GitHub, {query.data.summary.tracked} tracked.
			{:else}
				&nbsp;
			{/if}
		</p>
	</header>

	{#if query.isError}
		<div class="mt-6">
			<ErrorState title="Could not load the repositories" message={query.error.message} onretry={() => query.refetch()} />
		</div>
	{:else if query.isPending}
		<div class="mt-6 space-y-3">{#each { length: 8 } as _, i (i)}<Skeleton class="h-16 rounded-xl" />{/each}</div>
	{:else if repos.length === 0}
		<div class="mt-6">
			<EmptyState title="No repositories yet" message="Run a scan from the dashboard to pull in your GitHub repositories." />
		</div>
	{:else}
		<div class="mt-6 space-y-4">
			<div class="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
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

				<div class="flex items-center gap-2 text-sm">
					<label for="sort" class="text-muted">Sort</label>
					<select
						id="sort"
						bind:value={sort}
						class="cursor-pointer rounded-lg border border-line-2 bg-surface px-3 py-2 text-sm focus:border-accent focus:outline-none"
					>
						{#each Object.entries(SORT_LABELS) as [key, label] (key)}
							<option value={key}>{label}</option>
						{/each}
					</select>
				</div>
			</div>

			<div class="flex flex-col gap-3">
				<div class="flex flex-wrap gap-2" role="group" aria-label="Filter by status">
					{#each statusFilters as filter (filter)}
						<button type="button" aria-pressed={status === filter} onclick={() => (status = filter)} class={chip(status === filter)}>
							{filter}<span class="ml-1 font-mono opacity-70">{statusCounts[filter]}</span>
						</button>
					{/each}
				</div>
				<div class="flex flex-wrap gap-2" role="group" aria-label="Filter by who can see it">
					{#each visibilityFilters as filter (filter)}
						<button type="button" aria-pressed={visibility === filter} onclick={() => (visibility = filter)} class={chip(visibility === filter)}>
							{visibilityLabel(filter)}<span class="ml-1 font-mono opacity-70">{visibilityCounts[filter]}</span>
						</button>
					{/each}
				</div>
			</div>

			<p class="sr-only" aria-live="polite">{shown.length} of {repos.length} repositories shown</p>

			{#if shown.length === 0}
				<EmptyState title="Nothing matches" message="No repository matches your search and filters.">
					<button
						type="button"
						onclick={clearFilters}
						class="mt-6 cursor-pointer rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted"
					>
						Clear filters
					</button>
				</EmptyState>
			{:else}
				<div class="overflow-hidden rounded-xl border border-line bg-surface">
					<!-- Column headings, only where there is room for columns -->
					<div class="hidden grid-cols-[minmax(0,1fr)_150px_70px_70px_110px_110px] items-center gap-4 border-b border-line px-5 py-3 text-xs font-medium tracking-wider text-muted uppercase md:grid">
						<span>Repository</span><span>Score</span><span>Change</span><span>Issues</span><span>Visible to</span><span>Scanned</span>
					</div>

					<ul class="divide-y divide-line">
						{#each shown as repo (repo.id)}
							<li>
								<a
									href="/admin/repositories/{repo.id}"
									class="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-x-4 gap-y-3 px-5 py-4 transition-colors hover:bg-surface-2 md:grid-cols-[minmax(0,1fr)_150px_70px_70px_110px_110px]"
								>
									<span class="min-w-0">
										<span class="block truncate font-mono text-sm font-bold" title={repo.name}>{repo.name}</span>
										<span class="mt-1 flex items-center gap-1.5 text-xs text-muted">
											{#if repo.language}
												<span class="size-2 shrink-0 rounded-full" style:background={languageColor(repo.language)} aria-hidden="true"></span>
												<span class="shrink-0">{repo.language}</span>
												<span aria-hidden="true">·</span>
											{/if}
											<span class="truncate">{repo.description ?? 'No description'}</span>
										</span>
									</span>

									<!-- On phones the score sits beside the name; on wider screens it gets its own column -->
									<span class="flex items-center gap-3 md:contents">
										<span class="flex items-center gap-3 md:order-none">
											<ScoreRing score={repo.score} status={repo.status} size={36} stroke={4} />
											<span class="hidden md:block"><StatusBadge status={repo.status} /></span>
										</span>
									</span>

									<span class="col-span-2 flex flex-wrap items-center gap-x-4 gap-y-2 text-sm md:contents">
										<!-- A bare 0 or dash means nothing without the column heading, so phones only show real changes -->
										<span class={repo.scoreChange ? '' : 'hidden md:inline'}><ChangeIndicator change={repo.scoreChange} /></span>
										<span class="font-mono {repo.openIssues > 0 ? 'text-warn' : 'text-muted'}">
											{repo.openIssues}<span class="ml-1 font-sans text-xs text-muted md:hidden">{repo.openIssues === 1 ? 'issue' : 'issues'}</span>
										</span>
										<VisibilityBadge {repo} />
										<span class="text-xs text-muted">{repo.lastScannedAt ? formatRelative(repo.lastScannedAt) : 'Never'}</span>
										<span class="md:hidden"><StatusBadge status={repo.status} /></span>
									</span>
								</a>
							</li>
						{/each}
					</ul>
				</div>
			{/if}
		</div>
	{/if}
</main>
