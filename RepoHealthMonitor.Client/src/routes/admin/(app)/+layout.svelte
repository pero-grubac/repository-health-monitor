<script lang="ts">
	import { Activity, ChartLine, CircleAlert, Eye, FileText, FolderGit2, History, KeyRound, LayoutDashboard, LogOut, SlidersHorizontal } from 'lucide-svelte';
	import { goto } from '$app/navigation';
	import { page } from '$app/state';
	import { logout } from '#lib/api/auth.ts';
	import { ApiError } from '#lib/api/client.ts';
	import { queryClient } from '#lib/query.ts';

	let { data, children } = $props();

	let signingOut = $state(false);
	let phoneNav = $state<HTMLElement>();

	// On a phone the nav is a row that scrolls sideways, and the current page's link can sit off-screen.
	// Bring it into view whenever the page changes.
	$effect(() => {
		page.url.pathname;
		const nav = phoneNav;
		if (!nav) return;

		const reveal = () =>
			nav.querySelector('[aria-current="page"]')?.scrollIntoView({ inline: 'center', block: 'nearest' });
		reveal();

		// The web font is wider than the fallback, so the links grow shortly after first paint and the first
		// scroll would land short. Watch the links for a moment and re-reveal when they resize, then stop, so
		// the visitor's own scrolling is never fought.
		const observer = new ResizeObserver(reveal);
		nav.querySelectorAll('a').forEach((link) => observer.observe(link));
		const stop = setTimeout(() => observer.disconnect(), 3000);

		return () => {
			observer.disconnect();
			clearTimeout(stop);
		};
	});

	// Only pages that exist get a link. Reports arrive in the next step.
	const nav = [
		{ href: '/admin', label: 'Dashboard', icon: LayoutDashboard, exact: true },
		{ href: '/admin/repositories', label: 'Repositories', icon: FolderGit2, exact: false },
		{ href: '/admin/issues', label: 'Issues', icon: CircleAlert, exact: false },
		{ href: '/admin/scans', label: 'Scan history', icon: History, exact: false },
		{ href: '/admin/analytics', label: 'Analytics', icon: ChartLine, exact: false },
		{ href: '/admin/reports', label: 'Reports', icon: FileText, exact: false },
		{ href: '/admin/visibility', label: 'Visibility', icon: Eye, exact: false },
		{ href: '/admin/rules', label: 'Rules', icon: SlidersHorizontal, exact: false },
		{ href: '/admin/passcodes', label: 'Passcodes', icon: KeyRound, exact: false }
	];

	const isActive = (item: (typeof nav)[number]) =>
		item.exact ? page.url.pathname === item.href : page.url.pathname.startsWith(item.href);

	// If the admin session ends while a page is open, any admin request comes back 401: go and sign in again.
	$effect(() =>
		queryClient.getQueryCache().subscribe((event) => {
			if (event.type === 'updated' && event.action.type === 'error') {
				const error = event.action.error;
				if (error instanceof ApiError && error.status === 401) goto('/admin/login');
			}
		})
	);

	async function signOut() {
		signingOut = true;
		try {
			await logout();
		} finally {
			// Drop anything cached for the admin, and reload so no admin state survives in memory.
			queryClient.clear();
			window.location.assign('/');
		}
	}
</script>

<svelte:head><meta name="robots" content="noindex" /></svelte:head>

{#snippet brand()}
	<a href="/admin" class="flex items-center gap-3" aria-label="RepoHealth admin home">
		<span class="flex size-8 items-center justify-center rounded-lg bg-accent text-black">
			<Activity class="size-4" strokeWidth={3} aria-hidden="true" />
		</span>
		<span class="font-mono text-sm leading-tight font-bold">Repo<span class="text-accent">Health</span></span>
	</a>
{/snippet}

{#snippet links(vertical: boolean)}
	{#each nav as item (item.href)}
		<a
			href={item.href}
			aria-current={isActive(item) ? 'page' : undefined}
			class="flex items-center gap-2.5 rounded-lg text-sm font-medium whitespace-nowrap transition-colors {vertical
				? 'px-3 py-2'
				: 'px-3 py-2'} {isActive(item) ? 'bg-accent/10 text-accent' : 'text-muted hover:bg-line hover:text-fg'}"
		>
			<item.icon class="size-4 shrink-0" aria-hidden="true" />
			{item.label}
		</a>
	{/each}
{/snippet}

<div class="min-h-screen lg:grid lg:grid-cols-[232px_minmax(0,1fr)]">
	<!-- Desktop sidebar -->
	<aside class="sticky top-0 hidden h-screen flex-col border-r border-line bg-surface lg:flex">
		<div class="flex h-16 items-center border-b border-line px-5">{@render brand()}</div>

		<nav class="flex-1 space-y-1 p-3" aria-label="Admin">
			{@render links(true)}
		</nav>

		<div class="border-t border-line p-4">
			<p class="truncate text-sm font-medium" title={data.session.name ?? ''}>{data.session.name}</p>
			<p class="text-xs text-muted">Admin</p>
			<button
				type="button"
				onclick={signOut}
				disabled={signingOut}
				class="mt-3 inline-flex w-full cursor-pointer items-center justify-center gap-2 rounded-lg border border-line-2 px-3 py-1.5 text-sm font-medium transition-colors hover:border-muted disabled:opacity-60"
			>
				<LogOut class="size-4" aria-hidden="true" /> Sign out
			</button>
		</div>
	</aside>

	<div class="flex min-w-0 flex-col">
		<!-- Phone and tablet: a top bar and a nav row instead of the sidebar -->
		<div class="border-b border-line lg:hidden">
			<div class="flex h-14 items-center justify-between px-4">
				{@render brand()}
				<button
					type="button"
					onclick={signOut}
					disabled={signingOut}
					class="inline-flex cursor-pointer items-center gap-2 rounded-lg border border-line-2 px-3 py-1.5 text-sm font-medium transition-colors hover:border-muted disabled:opacity-60"
				>
					<LogOut class="size-4" aria-hidden="true" /> Sign out
				</button>
			</div>
			<nav bind:this={phoneNav} class="flex gap-1 overflow-x-auto px-3 pb-2" aria-label="Admin">
				{@render links(false)}
			</nav>
		</div>

		<div class="min-w-0 flex-1">
			{@render children()}
		</div>
	</div>
</div>
