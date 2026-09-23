<script lang="ts">
	import { Inbox } from 'lucide-svelte';
	import type { Snippet } from 'svelte';

	interface Props {
		title: string;
		message: string;
		children?: Snippet;
	}

	let { title, message, children }: Props = $props();
</script>

<div class="flex flex-col items-center rounded-xl border border-dashed border-line-2 px-6 py-14 text-center">
	<Inbox class="size-8 text-muted" aria-hidden="true" />
	<h2 class="mt-4 font-mono text-base font-bold">{title}</h2>
	<p class="mt-1 max-w-md text-sm text-muted">{message}</p>
	{@render children?.()}
</div>
