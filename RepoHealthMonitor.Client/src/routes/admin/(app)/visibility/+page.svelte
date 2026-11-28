<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { Lock, Search } from 'lucide-svelte';
	import { page } from '$app/state';
	import { getAdminRepos, setVisibility, setVisibilityBulk } from '#lib/api/admin.ts';
	import type { AdminReposResponse, VisibilityChange } from '#lib/api/types.ts';
	import {
		VISIBILITY_META,
		applyVisibility,
		audienceOf,
		countByVisibility,
		describeChange,
		filterAdminRepos,
		sharesWithOthers,
		sortAdminRepos,
		type VisibilityFilter
	} from '#lib/adminRepos.ts';
	import { asSentence } from '#lib/format.ts';
	import { queryClient } from '#lib/query.ts';
	import AudiencePicker from '#lib/components/AudiencePicker.svelte';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import ScoreRing from '#lib/components/ScoreRing.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import Toggle from '#lib/components/Toggle.svelte';

	const KEY = ['admin', 'repos'];

	const query = createQuery(() => ({
		queryKey: KEY,
		queryFn: ({ signal }) => getAdminRepos(signal),
		staleTime: 30_000
	}));

	// A link from a repository's page arrives with its name, so the list starts on that repository.
	let search = $state(page.url.searchParams.get('search') ?? '');
	let filter = $state<VisibilityFilter>('All');
	let selected = $state<number[]>([]);
	/** Repositories whose change is being saved: their controls wait until it lands. */
	let saving = $state<number[]>([]);
	let notice = $state<{ kind: 'ok' | 'error'; text: string } | null>(null);

	const repos = $derived(query.data?.repos ?? []);
	const counts = $derived(countByVisibility(repos));
	const shown = $derived(sortAdminRepos(filterAdminRepos(repos, { query: search, status: 'All', visibility: filter }), 'name'));
	/** Private repositories in the selection: they can be hidden or scanned, but never shared. */
	const selectedPrivate = $derived(repos.filter((r) => r.isPrivate && selected.includes(r.id)));
	const allShownSelected = $derived(shown.length > 0 && shown.every((r) => selected.includes(r.id)));

	const filters: VisibilityFilter[] = ['All', 'public', 'friends', 'hidden', 'private', 'untracked'];
	const filterLabel = (f: VisibilityFilter) => (f === 'All' ? 'All' : VISIBILITY_META[f].label);

	/**
	 * Applies a change on screen at once, saves it, and puts back only the repositories that failed to save.
	 * Whatever happened, the list is refetched afterwards so it always ends up matching the server.
	 */
	async function change(ids: number[], change: VisibilityChange) {
		const previous = queryClient.getQueryData<AdminReposResponse>(KEY);
		if (!previous || ids.length === 0) return;

		const before = new Map(previous.repos.filter((r) => ids.includes(r.id)).map((r) => [r.id, r]));
		queryClient.setQueryData<AdminReposResponse>(KEY, { ...previous, repos: applyVisibility(previous.repos, ids, change) });
		saving = [...saving, ...ids];
		notice = null;

		try {
			if (ids.length === 1) await setVisibility(ids[0], change);
			else await setVisibilityBulk(ids, change);
			notice = { kind: 'ok', text: ids.length === 1 ? 'Saved.' : `Saved for ${ids.length} repositories.` };
		} catch (error) {
			queryClient.setQueryData<AdminReposResponse>(KEY, (current) =>
				current && { ...current, repos: current.repos.map((r) => before.get(r.id) ?? r) }
			);
			notice = { kind: 'error', text: `${asSentence(error instanceof Error ? error.message : 'Could not save')} Nothing was changed.` };
		} finally {
			saving = saving.filter((id) => !ids.includes(id));
			queryClient.invalidateQueries({ queryKey: KEY });
		}
	}

	const toggleSelected = (id: number) => (selected = selected.includes(id) ? selected.filter((s) => s !== id) : [...selected, id]);
	const toggleAllShown = () =>
		(selected = allShownSelected ? selected.filter((id) => !shown.some((r) => r.id === id)) : [...new Set([...selected, ...shown.map((r) => r.id)])]);

	async function bulk(changeToApply: VisibilityChange) {
		if (sharesWithOthers(changeToApply) && selectedPrivate.length > 0) return;

		const ids = [...selected];
		await change(ids, changeToApply);
		selected = [];
	}

	const bulkActions: { label: string; change: VisibilityChange }[] = [
		{ label: 'Public', change: { audience: 'Public' } },
		{ label: 'Friends only', change: { audience: 'Friends' } },
		{ label: 'Hidden', change: { audience: 'Hidden' } },
		{ label: 'Start scanning', change: { isTracked: true } },
		{ label: 'Stop scanning', change: { isTracked: false } }
	];

	const chip = (active: boolean) =>
		`cursor-pointer rounded-full border px-3 py-1 text-xs font-medium transition-colors ${
			active ? 'border-accent bg-accent/10 text-accent' : 'border-line-2 text-muted hover:border-muted hover:text-fg'
		}`;
</script>

<svelte:head><title>Visibility · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<header>
		<h1 class="font-mono text-2xl font-bold">Visibility</h1>
		<p class="mt-1 max-w-2xl text-sm text-muted">
			Choose who can see each repository. New repositories start hidden. Guests may see a change a few minutes late,
			because their pages are cached briefly. Turning scanning off also takes a repository's issues out of your lists and counts (they are kept, and come back if you turn it on again).
		</p>
	</header>

	<div class="mt-4 min-h-6 text-sm" aria-live="polite">
		{#if notice}
			<p class={notice.kind === 'ok' ? 'text-accent' : 'text-danger'} role={notice.kind === 'error' ? 'alert' : undefined}>{notice.text}</p>
		{/if}
	</div>

	{#if query.isError}
		<ErrorState title="Could not load the repositories" message={query.error.message} onretry={() => query.refetch()} />
	{:else if query.isPending}
		<div class="space-y-3">{#each { length: 8 } as _, i (i)}<Skeleton class="h-16 rounded-xl" />{/each}</div>
	{:else if repos.length === 0}
		<EmptyState title="No repositories yet" message="Run a scan from the dashboard to pull in your GitHub repositories." />
	{:else}
		<div class="space-y-4">
			<div class="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
				<div class="relative sm:w-72">
					<label for="search" class="sr-only">Search repositories</label>
					<Search class="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted" aria-hidden="true" />
					<input id="search" type="search" bind:value={search} placeholder="Search repositories" class="w-full rounded-lg border border-line-2 bg-surface py-2 pr-3 pl-9 text-sm placeholder:text-muted focus:border-accent focus:outline-none" />
				</div>
				<div class="flex flex-wrap gap-2" role="group" aria-label="Filter by who can see it">
					{#each filters as f (f)}
						<button type="button" aria-pressed={filter === f} onclick={() => (filter = f)} class={chip(filter === f)}>
							{filterLabel(f)}<span class="ml-1 font-mono opacity-70">{counts[f]}</span>
						</button>
					{/each}
				</div>
			</div>

			{#if selected.length > 0}
				<div class="sticky top-2 z-10 flex flex-wrap items-center gap-2 rounded-xl border border-accent/30 bg-surface p-3 shadow-lg" role="region" aria-label="Bulk actions">
					<span class="mr-1 text-sm"><strong class="font-mono">{selected.length}</strong> selected</span>
					{#each bulkActions as action (action.label)}
						<button
							type="button"
							onclick={() => bulk(action.change)}
							disabled={sharesWithOthers(action.change) && selectedPrivate.length > 0}
							title={sharesWithOthers(action.change) && selectedPrivate.length > 0
								? `${selectedPrivate.map((r) => r.name).join(', ')} ${selectedPrivate.length === 1 ? 'is' : 'are'} private on GitHub and cannot be shared`
								: describeChange(selected.length, action.change)}
							class="cursor-pointer rounded-lg border border-line-2 bg-surface-2 px-3 py-1.5 text-xs font-medium transition-colors hover:border-accent hover:text-accent disabled:cursor-not-allowed disabled:opacity-40 disabled:hover:border-line-2 disabled:hover:text-fg"
						>
							{action.label}
						</button>
					{/each}
					<button type="button" onclick={() => (selected = [])} class="ml-auto cursor-pointer text-xs text-muted transition-colors hover:text-fg">Clear selection</button>
				</div>
			{/if}

			{#if shown.length === 0}
				<EmptyState title="Nothing matches" message="No repository matches your search and filter.">
					<button type="button" onclick={() => { search = ''; filter = 'All'; }} class="mt-6 cursor-pointer rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted">Clear filters</button>
				</EmptyState>
			{:else}
				<div class="overflow-hidden rounded-xl border border-line bg-surface">
					<div class="hidden grid-cols-[28px_minmax(0,1fr)_56px_210px_140px] items-center gap-4 border-b border-line px-5 py-3 text-xs font-medium tracking-wider text-muted uppercase md:grid">
						<input type="checkbox" checked={allShownSelected} onchange={toggleAllShown} aria-label="Select all shown repositories" class="size-4 cursor-pointer accent-[var(--color-accent)]" />
						<span>Repository</span><span class="text-center">Score</span><span>Who can see it</span><span>Scanned</span>
					</div>

					<ul class="divide-y divide-line">
						{#each shown as repo (repo.id)}
							{@const busy = saving.includes(repo.id)}
							<li class="grid grid-cols-[28px_minmax(0,1fr)_auto] items-center gap-x-4 gap-y-3 px-5 py-4 md:grid-cols-[28px_minmax(0,1fr)_56px_210px_140px] {repo.isTracked ? '' : 'bg-bg/40'}">
								<input type="checkbox" checked={selected.includes(repo.id)} onchange={() => toggleSelected(repo.id)} aria-label="Select {repo.name}" class="size-4 cursor-pointer accent-[var(--color-accent)]" />

								<span class="min-w-0">
									<a href="/admin/repositories/{repo.id}" class="block truncate font-mono text-sm font-bold transition-colors hover:text-accent" title={repo.name}>{repo.name}</a>
									<span class="mt-0.5 block truncate text-xs text-muted">{repo.description ?? 'No description'}</span>
								</span>

								<span class="flex justify-center"><ScoreRing score={repo.score} status={repo.status} size={36} stroke={4} /></span>

								<span class="col-span-3 col-start-1 flex w-full max-w-[260px] items-center md:col-span-1 md:col-start-auto md:max-w-none">
									{#if repo.isPrivate}
										<span class="inline-flex w-full items-center justify-center gap-2 rounded-lg border border-[#a78bfa]/40 bg-[#a78bfa]/10 px-3 py-1.5 text-xs font-medium whitespace-nowrap text-[#c4b5fd]" title="{VISIBILITY_META.private.description}. Private repositories cannot be shared.">
											<Lock class="size-3.5" aria-hidden="true" /> Private: only you
										</span>
									{:else}
										<AudiencePicker value={audienceOf(repo)} label={repo.name} disabled={busy} onchange={(audience) => change([repo.id], { audience })} />
									{/if}
								</span>

								<span class="col-span-3 col-start-1 flex items-center gap-3 md:col-span-1 md:col-start-auto">
									<Toggle checked={repo.isTracked} label="Scan {repo.name}" disabled={busy} onchange={(isTracked) => change([repo.id], { isTracked })} />
									<span class="text-xs text-muted">{repo.isTracked ? 'Scanned' : 'Not scanned'}</span>
								</span>
							</li>
						{/each}
					</ul>
				</div>
			{/if}
		</div>
	{/if}
</main>
