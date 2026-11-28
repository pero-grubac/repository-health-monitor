<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { ArrowLeft, ExternalLink, TrendingDown, TrendingUp } from 'lucide-svelte';
	import { page } from '$app/state';
	import { getPublicRepo } from '#lib/api/public.ts';
	import { formatRelative, languageColor, safeExternalUrl } from '#lib/format.ts';
	import { scoreChange } from '#lib/repos.ts';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import ScoreChart from '#lib/components/ScoreChart.svelte';
	import ScoreRing from '#lib/components/ScoreRing.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatusBadge from '#lib/components/StatusBadge.svelte';

	const id = $derived(Number(page.params.id));

	const query = createQuery(() => ({
		queryKey: ['public', 'repo', id],
		queryFn: ({ signal }) => getPublicRepo(id, signal),
		enabled: Number.isInteger(id)
	}));

	const repo = $derived(query.data?.repo);
	const history = $derived(query.data?.history ?? []);
	const change = $derived(scoreChange(history));
	const githubUrl = $derived(repo ? safeExternalUrl(repo.htmlUrl) : null);
</script>

<svelte:head>
	<title>{repo ? `${repo.name} · RepoHealth` : 'Repository · RepoHealth'}</title>
</svelte:head>

<main class="mx-auto max-w-4xl px-4 py-10 sm:px-6">
	<a href="/" class="inline-flex items-center gap-2 text-sm text-muted transition-colors hover:text-fg">
		<ArrowLeft class="size-4" aria-hidden="true" /> All repositories
	</a>

	{#if query.isError}
		<div class="mt-8">
			{#if query.error.message === 'Not found'}
				<EmptyState
					title="Repository not found"
					message="It may be private, or it does not exist."
				/>
			{:else}
				<ErrorState
					title="Could not load this repository"
					message={query.error.message}
					onretry={() => query.refetch()}
				/>
			{/if}
		</div>
	{:else if query.isPending || !repo}
		<div class="mt-8 space-y-6">
			<Skeleton class="h-9 w-64" />
			<Skeleton class="h-5 w-96 max-w-full" />
			<Skeleton class="h-56 rounded-xl" />
		</div>
	{:else}
		<header class="mt-8 flex flex-col gap-6 sm:flex-row sm:items-start sm:justify-between">
			<div class="min-w-0">
				<h1 class="font-mono text-2xl font-bold break-words sm:text-3xl">{repo.name}</h1>
				<p class="mt-3 max-w-xl text-muted">{repo.description ?? 'No description'}</p>
				<div class="mt-4 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm text-muted">
					{#if repo.language}
						<span class="flex items-center gap-1.5">
							<span class="size-2.5 rounded-full" style:background={languageColor(repo.language)} aria-hidden="true"></span>
							{repo.language}
						</span>
					{/if}
					<span>{repo.lastScannedAt ? `Scanned ${formatRelative(repo.lastScannedAt)}` : 'Not scanned yet'}</span>
				</div>
			</div>

			{#if githubUrl}
				<a
					href={githubUrl}
					target="_blank"
					rel="noopener noreferrer"
					class="inline-flex shrink-0 items-center gap-2 self-start rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted"
				>
					View on GitHub <ExternalLink class="size-4" aria-hidden="true" />
				</a>
			{/if}
		</header>

		<div class="mt-8 grid gap-4 md:grid-cols-[240px_1fr]">
			<section class="flex flex-col items-center rounded-xl border border-line bg-surface p-6 text-center" aria-label="Current score">
				<ScoreRing score={repo.score} status={repo.status} size={128} stroke={9} />
				<div class="mt-4"><StatusBadge status={repo.status} /></div>
				{#if change !== null}
					<p
						class="mt-4 flex items-center justify-center gap-1.5 text-sm {change > 0 ? 'text-accent' : change < 0 ? 'text-danger' : 'text-muted'}"
					>
						{#if change > 0}<TrendingUp class="size-4" aria-hidden="true" />{:else if change < 0}<TrendingDown class="size-4" aria-hidden="true" />{/if}
						{change > 0 ? '+' : ''}{change} vs previous scan
					</p>
				{/if}
			</section>

			<section class="rounded-xl border border-line bg-surface p-6" aria-labelledby="history-heading">
				<h2 id="history-heading" class="font-mono text-sm font-bold">Score history</h2>
				{#if history.length === 0}
					<p class="mt-4 text-sm text-muted">No scans yet. The score appears after the first scan.</p>
				{:else}
					<div class="mt-4">
						<ScoreChart points={history} status={repo.status} />
					</div>
				{/if}
			</section>
		</div>
	{/if}
</main>
