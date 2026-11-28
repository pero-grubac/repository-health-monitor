<script lang="ts">
	import { Activity, LogOut } from 'lucide-svelte';
	import { logout } from '#lib/api/auth.ts';
	import { formatRelative } from '#lib/format.ts';
	import { queryClient } from '#lib/query.ts';

	let { data, children } = $props();

	let signingOut = $state(false);
	const isAdmin = $derived(data.session.role === 'admin');

	async function signOut() {
		signingOut = true;
		try {
			await logout();
		} finally {
			// Drop everything cached for a friend, and reload so none of it survives in memory.
			queryClient.clear();
			window.location.assign('/');
		}
	}
</script>

<svelte:head><meta name="robots" content="noindex" /></svelte:head>

<div class="flex min-h-screen flex-col">
	<header class="border-b border-line">
		<div class="mx-auto flex h-16 max-w-6xl items-center justify-between gap-4 px-4 sm:px-6">
			<a href="/friends" class="flex items-center gap-3" aria-label="RepoHealth friend home">
				<span class="flex size-8 items-center justify-center rounded-lg bg-accent text-black">
					<Activity class="size-4" strokeWidth={3} aria-hidden="true" />
				</span>
				<span class="font-mono text-sm font-bold">Repo<span class="text-accent">Health</span></span>
				<span class="rounded border border-line-2 px-1.5 py-0.5 font-mono text-[10px] text-muted uppercase">Friend</span>
			</a>

			<div class="flex items-center gap-4 text-sm">
				<span class="hidden text-right text-muted sm:block">
					{data.session.name}
					{#if !isAdmin && data.session.expiresAt}
						<span class="block text-xs">Access ends {formatRelative(data.session.expiresAt)}</span>
					{/if}
				</span>
				<button
					type="button"
					onclick={signOut}
					disabled={signingOut}
					class="inline-flex cursor-pointer items-center gap-2 rounded-lg border border-line-2 bg-surface px-3 py-1.5 font-medium transition-colors hover:border-muted disabled:opacity-60"
				>
					<LogOut class="size-4" aria-hidden="true" /> {isAdmin ? 'Leave' : 'Sign out'}
				</button>
			</div>
		</div>
	</header>

	<div class="flex-1">
		{@render children()}
	</div>
</div>
