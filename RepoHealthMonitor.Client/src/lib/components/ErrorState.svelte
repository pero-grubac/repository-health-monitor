<script lang="ts">
	import { TriangleAlert } from 'lucide-svelte';

	interface Props {
		title?: string;
		message: string;
		onretry?: () => void;
	}

	let { title = 'Something went wrong', message, onretry }: Props = $props();
</script>

<div
	class="flex flex-col items-center rounded-xl border border-danger/30 bg-danger/5 px-6 py-12 text-center"
	role="alert"
>
	<TriangleAlert class="size-8 text-danger" aria-hidden="true" />
	<h2 class="mt-4 font-mono text-base font-bold">{title}</h2>
	<p class="mt-1 max-w-md text-sm text-muted">{message}</p>
	{#if onretry}
		<button
			type="button"
			onclick={onretry}
			class="mt-6 cursor-pointer rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted"
		>
			Try again
		</button>
	{/if}
</div>
