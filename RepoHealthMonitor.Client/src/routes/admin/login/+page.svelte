<script lang="ts">
	import { Activity, ArrowLeft, TriangleAlert } from 'lucide-svelte';
	import { GITHUB_LOGIN_URL } from '#lib/api/auth.ts';
	import { loginErrorMessage } from '#lib/loginErrors.ts';

	let { data } = $props();

	const message = $derived(loginErrorMessage(data.error));
</script>

<svelte:head>
	<title>Admin sign-in · RepoHealth</title>
	<meta name="robots" content="noindex" />
</svelte:head>

<main class="mx-auto flex min-h-screen max-w-sm flex-col justify-center px-4">
	<a href="/" class="mb-8 inline-flex items-center gap-2 text-sm text-muted transition-colors hover:text-fg">
		<ArrowLeft class="size-4" aria-hidden="true" /> Back to the repositories
	</a>

	<div class="rounded-xl border border-line bg-surface p-8">
		<span class="flex size-10 items-center justify-center rounded-lg bg-accent text-black">
			<Activity class="size-5" strokeWidth={3} aria-hidden="true" />
		</span>
		<h1 class="mt-5 font-mono text-lg font-bold">Admin sign-in</h1>
		<p class="mt-2 text-sm text-muted">Only the owner of this site can sign in.</p>

		{#if message}
			<div
				class="mt-6 flex gap-3 rounded-lg border border-danger/30 bg-danger/5 p-3 text-sm"
				role="alert"
			>
				<TriangleAlert class="mt-0.5 size-4 shrink-0 text-danger" aria-hidden="true" />
				<p>{message}</p>
			</div>
		{/if}

		<!-- A full page load on purpose: the API answers with a redirect to GitHub, which the router must not handle. -->
		<a
			href={GITHUB_LOGIN_URL}
			data-sveltekit-reload
			class="mt-6 flex w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-bold text-black transition-opacity hover:opacity-90"
		>
			Sign in with GitHub
		</a>
	</div>
</main>
