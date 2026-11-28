<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { ArrowLeft, ExternalLink } from 'lucide-svelte';
	import { page } from '$app/state';
	import { getAdminRepo } from '#lib/api/admin.ts';
	import { VISIBILITY_META, visibilityLink, visibilityOf } from '#lib/adminRepos.ts';
	import { pointsLost } from '#lib/checks.ts';
	import { formatRelative, languageColor, safeExternalUrl } from '#lib/format.ts';
	import ChangeIndicator from '#lib/components/ChangeIndicator.svelte';
	import CheckList from '#lib/components/CheckList.svelte';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import IssueList from '#lib/components/IssueList.svelte';
	import ScoreChart from '#lib/components/ScoreChart.svelte';
	import ScoreRing from '#lib/components/ScoreRing.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatusBadge from '#lib/components/StatusBadge.svelte';
	import VisibilityBadge from '#lib/components/VisibilityBadge.svelte';

	const id = $derived(Number(page.params.id));

	const query = createQuery(() => ({
		queryKey: ['admin', 'repo', id],
		queryFn: ({ signal }) => getAdminRepo(id, signal),
		enabled: Number.isInteger(id),
		staleTime: 30_000
	}));

	const detail = $derived(query.data);
	const repo = $derived(detail?.repo);
	const githubUrl = $derived(repo ? safeExternalUrl(repo.htmlUrl) : null);
	const lost = $derived(detail ? pointsLost(detail.checks) : 0);
</script>

<svelte:head>
	<title>{repo ? `${repo.name} · RepoHealth admin` : 'Repository · RepoHealth admin'}</title>
</svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<a href="/admin/repositories" class="inline-flex items-center gap-2 text-sm text-muted transition-colors hover:text-fg">
		<ArrowLeft class="size-4" aria-hidden="true" /> All repositories
	</a>

	{#if query.isError}
		<div class="mt-8">
			{#if query.error.message === 'Not found'}
				<EmptyState title="Repository not found" message="It may have been removed from GitHub." />
			{:else}
				<ErrorState title="Could not load this repository" message={query.error.message} onretry={() => query.refetch()} />
			{/if}
		</div>
	{:else if query.isPending || !detail || !repo}
		<div class="mt-8 space-y-6">
			<Skeleton class="h-9 w-64" /><Skeleton class="h-5 w-96 max-w-full" /><Skeleton class="h-56 rounded-xl" /><Skeleton class="h-72 rounded-xl" />
		</div>
	{:else}
		<header class="mt-6 flex flex-col gap-6 sm:flex-row sm:items-start sm:justify-between">
			<div class="min-w-0">
				<h1 class="font-mono text-2xl font-bold break-words sm:text-3xl">{repo.name}</h1>
				<p class="mt-3 max-w-xl text-muted">{repo.description ?? 'No description'}</p>
				<div class="mt-4 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm text-muted">
					{#if repo.language}
						<span class="flex items-center gap-1.5">
							<span class="size-2.5 rounded-full" style:background={languageColor(repo.language)} aria-hidden="true"></span>{repo.language}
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

		<div class="mt-8 grid gap-4 md:grid-cols-[240px_minmax(0,1fr)]">
			<section class="flex flex-col items-center rounded-xl border border-line bg-surface p-6 text-center" aria-label="Current score">
				<ScoreRing score={repo.score} status={repo.status} size={128} stroke={9} />
				<div class="mt-4"><StatusBadge status={repo.status} /></div>
				{#if lost > 0}
					<p class="mt-4 text-sm text-muted"><span class="font-mono font-bold text-fg">{lost}</span> points to gain</p>
				{/if}
				{#if repo.scoreChange !== null}
					<p class="mt-2 flex items-center justify-center gap-2 text-sm text-muted"><ChangeIndicator change={repo.scoreChange} /> vs previous scan</p>
				{/if}
			</section>

			<section class="min-w-0 rounded-xl border border-line bg-surface p-6" aria-labelledby="history-heading">
				<h2 id="history-heading" class="font-mono text-sm font-bold">Score history</h2>
				{#if detail.history.length === 0}
					<p class="mt-4 text-sm text-muted">No scans yet. The score appears after the first scan.</p>
				{:else}
					<div class="mt-4"><ScoreChart points={detail.history} status={repo.status} /></div>
				{/if}
			</section>
		</div>

		<div class="mt-4 grid gap-4 lg:grid-cols-[minmax(0,1fr)_340px]">
			<section class="min-w-0 rounded-xl border border-line bg-surface p-6" aria-labelledby="checks-heading">
				<h2 id="checks-heading" class="font-mono text-sm font-bold">Health checks</h2>
				{#if detail.checks.length === 0}
					<p class="mt-4 text-sm text-muted">No check results yet.</p>
				{:else}
					<div class="mt-5"><CheckList checks={detail.checks} /></div>
				{/if}
			</section>

			<div class="min-w-0 space-y-4">
				<section class="rounded-xl border border-line bg-surface p-6" aria-labelledby="visibility-heading">
					<h2 id="visibility-heading" class="font-mono text-sm font-bold">Visibility</h2>
					<div class="mt-4 flex items-center gap-3"><VisibilityBadge {repo} /></div>
					<p class="mt-2 text-sm text-muted">{VISIBILITY_META[visibilityOf(repo)].description}.</p>
					<dl class="mt-4 space-y-2 border-t border-line pt-4 text-sm">
						<div class="flex justify-between gap-4"><dt class="text-muted">Scanned</dt><dd>{repo.isTracked ? 'Yes' : 'No'}</dd></div>
						<div class="flex justify-between gap-4"><dt class="text-muted">Guests</dt><dd>{repo.isTracked && repo.isPublic ? 'Can see it' : 'Cannot'}</dd></div>
						<div class="flex justify-between gap-4"><dt class="text-muted">Friends</dt><dd>{repo.isTracked && (repo.isPublic || repo.isFriendVisible) ? 'Can see it' : 'Cannot'}</dd></div>
						{#if repo.isFork}<div class="flex justify-between gap-4"><dt class="text-muted">Fork</dt><dd>Yes</dd></div>{/if}
						{#if repo.isArchived}<div class="flex justify-between gap-4"><dt class="text-muted">Archived</dt><dd>Yes</dd></div>{/if}
					</dl>
					<div class="mt-4 flex flex-wrap gap-x-5 gap-y-2 border-t border-line pt-4 text-sm">
						{#if repo.isPrivate}
							<span class="text-muted">Private on GitHub, so it cannot be shared.</span>
						{:else}
							<a href={visibilityLink(repo.name)} class="text-accent underline-offset-4 hover:underline">Change who can see it</a>
						{/if}
						<a href="/admin/rules?repo={repo.id}" class="text-accent underline-offset-4 hover:underline">Scan rules</a>
					</div>
				</section>

				<section class="rounded-xl border border-line bg-surface p-6" aria-labelledby="issues-heading">
					<h2 id="issues-heading" class="font-mono text-sm font-bold">Open issues <span class="ml-1 text-muted">{detail.openIssues.length}</span></h2>
					{#if detail.openIssues.length === 0}
						<p class="mt-4 text-sm text-muted">Nothing to fix. Every check passes.</p>
					{:else}
						<div class="mt-5"><IssueList issues={detail.openIssues} /></div>
					{/if}
				</section>

				{#if detail.recentlyClosed.length > 0}
					<section class="rounded-xl border border-line bg-surface p-6" aria-labelledby="closed-heading">
						<h2 id="closed-heading" class="font-mono text-sm font-bold">Recently fixed</h2>
						<div class="mt-5"><IssueList issues={detail.recentlyClosed} closed /></div>
					</section>
				{/if}
			</div>
		</div>
	{/if}
</main>
