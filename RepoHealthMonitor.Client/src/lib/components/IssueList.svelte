<script lang="ts">
	import type { Issue } from '#lib/api/types.ts';
	import { formatRelative } from '#lib/format.ts';
	import { SEVERITY_META } from '#lib/status.ts';

	interface Props {
		issues: Issue[];
		/** Closed issues say "fixed" and show when, open ones say "opened". */
		closed?: boolean;
	}

	let { issues, closed = false }: Props = $props();
</script>

<ul class="divide-y divide-line">
	{#each issues as issue (issue.id)}
		<li class="py-3 first:pt-0 last:pb-0">
			<div class="flex items-start gap-3">
				<span
					class="mt-1.5 size-2 shrink-0 rounded-full {closed ? 'bg-muted' : SEVERITY_META[issue.severity].dot}"
					aria-hidden="true"
				></span>
				<div class="min-w-0 flex-1">
					<p class="text-sm {closed ? 'text-muted line-through decoration-line-2' : ''}">{issue.title}</p>
					<p class="mt-1 text-xs text-muted">
						{#if !closed}<span class="font-medium">{SEVERITY_META[issue.severity].label}</span> ·{/if}
						{issue.checkName} ·
						{#if closed && issue.closedAt}
							fixed {formatRelative(issue.closedAt)}
						{:else}
							opened {formatRelative(issue.openedAt)}
						{/if}
					</p>
				</div>
			</div>
		</li>
	{/each}
</ul>
