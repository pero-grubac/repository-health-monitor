<script lang="ts">
	import '../app.css';
	// The fonts are served by this site, not by Google, so the page loads nothing from anywhere else and can say so in its policy.
	import '@fontsource/space-mono/latin-400.css';
	import '@fontsource/space-mono/latin-700.css';
	import '@fontsource/dm-sans/latin-300.css';
	import '@fontsource/dm-sans/latin-500.css';
	import '@fontsource/dm-sans/latin-700.css';
	import { QueryClientProvider } from '@tanstack/svelte-query';
	import favicon from '#lib/assets/favicon.svg';
	import { queryClient } from '#lib/query.ts';

	let { children } = $props();
</script>

<svelte:head>
	<link rel="icon" href={favicon} />
</svelte:head>

<QueryClientProvider client={queryClient}>
	{@render children()}
</QueryClientProvider>
