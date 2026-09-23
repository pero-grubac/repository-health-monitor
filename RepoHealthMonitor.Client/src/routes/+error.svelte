<script lang="ts">
	import { page } from '$app/state';
	import { ArrowLeft } from 'lucide-svelte';
</script>

<svelte:head><title>{page.status} · RepoHealth</title></svelte:head>

<main class="mx-auto flex min-h-screen max-w-xl flex-col items-center justify-center px-4 text-center">
	<p class="font-mono text-6xl font-bold text-accent">{page.status}</p>
	<h1 class="mt-4 font-mono text-lg font-bold">
		{page.status === 404 ? 'This page does not exist' : 'Something went wrong'}
	</h1>
	<a href="/" class="mt-8 inline-flex items-center gap-2 text-sm text-muted transition-colors hover:text-fg">
		<ArrowLeft class="size-4" aria-hidden="true" /> Back to the repositories
	</a>
</main>
