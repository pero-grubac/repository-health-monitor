<script lang="ts">
	/** A pulsing placeholder. Size it with the class prop, e.g. "h-4 w-32". */
	let { class: className = '' }: { class?: string } = $props();
</script>

<div class="animate-pulse rounded-md bg-line-2/60 {className}" aria-hidden="true"></div>
