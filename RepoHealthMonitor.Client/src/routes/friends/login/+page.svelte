<script lang="ts">
	import { ArrowLeft, Info, KeyRound, TriangleAlert } from 'lucide-svelte';
	import { goto } from '$app/navigation';
	import { ApiError } from '#lib/api/client.ts';
	import { redeemPasscode } from '#lib/api/friend.ts';
	import { queryClient } from '#lib/query.ts';

	let { data } = $props();

	let code = $state('');
	let busy = $state(false);
	let error = $state<string | null>(null);

	async function submit(event: SubmitEvent) {
		event.preventDefault();
		if (busy || !code.trim()) return;

		busy = true;
		error = null;
		try {
			await redeemPasscode(code);
			queryClient.clear();
			await goto('/friends');
		} catch (e) {
			// The API's own words for a wrong or expired code, or for too many attempts.
			error = e instanceof ApiError ? e.message : 'Something went wrong. Please try again.';
		} finally {
			busy = false;
		}
	}
</script>

<svelte:head>
	<title>Friend access · RepoHealth</title>
	<meta name="robots" content="noindex" />
</svelte:head>

<main class="mx-auto flex min-h-screen max-w-sm flex-col justify-center px-4">
	<a href="/" class="mb-8 inline-flex items-center gap-2 text-sm text-muted transition-colors hover:text-fg">
		<ArrowLeft class="size-4" aria-hidden="true" /> Back to the repositories
	</a>

	<form class="rounded-xl border border-line bg-surface p-8" onsubmit={submit}>
		<span class="flex size-10 items-center justify-center rounded-lg bg-accent text-black">
			<KeyRound class="size-5" aria-hidden="true" />
		</span>
		<h1 class="mt-5 font-mono text-lg font-bold">Friend access</h1>
		<p class="mt-2 text-sm text-muted">Enter the passcode you were given to see the full health breakdown.</p>

		{#if data.expired && !error}
			<div class="mt-6 flex gap-3 rounded-lg border border-line-2 bg-surface-2 p-3 text-sm" role="status">
				<Info class="mt-0.5 size-4 shrink-0 text-muted" aria-hidden="true" />
				<p>Your access has ended. Enter a new passcode to continue.</p>
			</div>
		{/if}

		{#if error}
			<div class="mt-6 flex gap-3 rounded-lg border border-danger/30 bg-danger/5 p-3 text-sm" role="alert">
				<TriangleAlert class="mt-0.5 size-4 shrink-0 text-danger" aria-hidden="true" />
				<p>{error}</p>
			</div>
		{/if}

		<label for="passcode" class="mt-6 block text-xs font-medium tracking-wider text-muted uppercase">Passcode</label>
		<input
			id="passcode"
			type="text"
			value={code}
			oninput={(e) => (code = e.currentTarget.value.toUpperCase())}
			placeholder="XXXX-XXXX-XXXX-XXXX"
			autocomplete="off"
			autocapitalize="characters"
			spellcheck="false"
			maxlength="32"
			required
			class="mt-2 w-full rounded-lg border border-line-2 bg-bg px-4 py-3 text-center font-mono text-base tracking-widest placeholder:text-muted/60 focus:border-accent focus:outline-none"
		/>

		<button
			type="submit"
			disabled={busy || !code.trim()}
			class="mt-4 w-full cursor-pointer rounded-lg bg-accent px-4 py-2.5 text-sm font-bold text-black transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-50"
		>
			{busy ? 'Checking…' : 'Continue'}
		</button>
	</form>
</main>
