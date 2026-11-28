<script lang="ts">
	import type { FriendRepo, PublicRepo } from '#lib/api/types.ts';
	import { formatRelative, languageColor } from '#lib/format.ts';
	import ScoreRing from './ScoreRing.svelte';
	import StatusBadge from './StatusBadge.svelte';

	interface Props {
		repo: PublicRepo | FriendRepo;
		/** Where the card links to. Guests and friends have different detail pages. */
		href?: string;
	}

	let { repo, href }: Props = $props();

	const link = $derived(href ?? `/repos/${repo.id}`);
	// Only friends get issue counts.
	const openIssues = $derived('openIssues' in repo ? repo.openIssues : null);
</script>

<a
	href={link}
	class="group flex flex-col gap-4 rounded-xl border border-line bg-surface p-5 transition-colors hover:border-line-2 hover:bg-surface-2"
>
	<div class="flex items-start justify-between gap-4">
		<div class="min-w-0">
			<h3 class="truncate font-mono text-[15px] font-bold group-hover:text-accent" title={repo.name}>
				{repo.name}
			</h3>
			<p class="mt-1 text-xs text-muted">
				{repo.lastScannedAt ? `Scanned ${formatRelative(repo.lastScannedAt)}` : 'Not scanned yet'}
				{#if openIssues !== null}
					·
					<span class={openIssues > 0 ? 'text-warn' : ''}>
						{openIssues === 0 ? 'No open issues' : `${openIssues} open ${openIssues === 1 ? 'issue' : 'issues'}`}
					</span>
				{/if}
			</p>
		</div>
		<ScoreRing score={repo.score} status={repo.status} />
	</div>

	<p class="line-clamp-2 min-h-10 text-sm leading-5 text-muted">
		{repo.description ?? 'No description'}
	</p>

	<div class="mt-auto flex items-center justify-between gap-3">
		{#if repo.language}
			<span class="flex items-center gap-1.5 text-xs text-muted">
				<span class="size-2.5 rounded-full" style:background={languageColor(repo.language)} aria-hidden="true"></span>
				{repo.language}
			</span>
		{:else}
			<span></span>
		{/if}
		<StatusBadge status={repo.status} />
	</div>
</a>
