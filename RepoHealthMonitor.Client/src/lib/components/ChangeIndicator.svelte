<script lang="ts">
	import { TrendingDown, TrendingUp } from 'lucide-svelte';

	/** Points gained or lost since `against`; null when there is nothing to compare. */
	let { change, against = 'the previous scan' }: { change: number | null; against?: string } = $props();
</script>

{#if change === null}
	<span class="text-muted" title="Nothing to compare with">—</span>
{:else if change === 0}
	<span class="font-mono text-muted" title="No change since {against}">0</span>
{:else}
	<span
		class="inline-flex items-center gap-1 font-mono {change > 0 ? 'text-accent' : 'text-danger'}"
		title="{change > 0 ? 'Up' : 'Down'} {Math.abs(change)} since {against}"
	>
		{#if change > 0}<TrendingUp class="size-3.5" aria-hidden="true" />{:else}<TrendingDown class="size-3.5" aria-hidden="true" />{/if}
		{change > 0 ? '+' : ''}{change}
		<span class="sr-only">{change > 0 ? 'up' : 'down'} since {against}</span>
	</span>
{/if}
