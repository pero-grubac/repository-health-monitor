<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { LoaderCircle } from 'lucide-svelte';
	import { getFixPreview } from '#lib/api/admin.ts';
	import type { AdminIssue } from '#lib/api/types.ts';
	import FixEditor from './FixEditor.svelte';

	interface Props {
		issue: AdminIssue;
		onclose: () => void;
		/** A draft pull request was opened. */
		onopened: (number: number, url: string) => void;
	}

	let { issue, onclose, onopened }: Props = $props();

	// Always fetched fresh, and never refetched behind the admin's back: the suggestion must match the repository as it is
	// now, and what has been typed into the boxes must not be replaced.
	const preview = createQuery(() => ({
		queryKey: ['admin', 'fix', issue.id],
		queryFn: ({ signal }) => getFixPreview(issue.id, signal),
		staleTime: 0,
		gcTime: 0,
		retry: false,
		refetchOnWindowFocus: false,
		refetchOnReconnect: false
	}));
</script>

<div class="mt-4 rounded-xl border border-line-2 bg-bg p-4 sm:ml-[92px]" role="group" aria-label="Suggested fix for {issue.repositoryName}">
	{#if preview.isError}
		<p class="text-sm text-danger" role="alert">{preview.error.message}</p>
		<div class="mt-3 flex gap-4">
			<button type="button" onclick={() => preview.refetch()} class="cursor-pointer text-sm text-accent underline-offset-4 hover:underline">Try again</button>
			<button type="button" onclick={onclose} class="cursor-pointer text-sm text-muted transition-colors hover:text-fg">Close</button>
		</div>
	{:else if preview.isPending || !preview.data}
		<p class="flex items-center gap-2 text-sm text-muted"><LoaderCircle class="size-4 animate-spin" aria-hidden="true" /> Looking at {issue.repositoryName} on GitHub…</p>
	{:else}
		<FixEditor {issue} preview={preview.data} {onclose} {onopened} />
	{/if}
</div>
