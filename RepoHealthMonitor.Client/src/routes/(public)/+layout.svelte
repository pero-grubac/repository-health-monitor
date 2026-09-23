<script lang="ts">
	import { Activity, ExternalLink, KeyRound } from 'lucide-svelte';

	let { children } = $props();
</script>

<div class="flex min-h-screen flex-col">
	<header class="border-b border-line">
		<div class="mx-auto flex h-16 max-w-6xl items-center justify-between px-4 sm:px-6">
			<a href="/" class="flex items-center gap-3" aria-label="RepoHealth home">
				<span class="flex size-8 items-center justify-center rounded-lg bg-accent text-black">
					<Activity class="size-4" strokeWidth={3} aria-hidden="true" />
				</span>
				<span class="font-mono text-sm font-bold">Repo<span class="text-accent">Health</span></span>
			</a>
			<nav class="flex items-center gap-4 text-sm whitespace-nowrap sm:gap-5" aria-label="Site">
				<a href="/friends/login" class="inline-flex items-center gap-1.5 text-muted transition-colors hover:text-fg">
					<KeyRound class="size-3.5 shrink-0" aria-hidden="true" /> Friend access
				</a>
				<a
					href="https://github.com/pero-grubac"
					target="_blank"
					rel="noopener noreferrer"
					aria-label="pero-grubac on GitHub"
					class="inline-flex items-center gap-1.5 text-muted transition-colors hover:text-fg"
				>
					<!-- The name is dropped on phones, where the two links would not fit on one line. -->
					<span class="hidden sm:inline">pero-grubac</span>
					<ExternalLink class="size-3.5 shrink-0" aria-hidden="true" />
				</a>
			</nav>
		</div>
	</header>

	<div class="flex-1">
		{@render children()}
	</div>

	<footer class="border-t border-line">
		<p class="mx-auto max-w-6xl px-4 py-6 text-xs text-muted sm:px-6">
			Public repositories are scanned weekly and scored 0–100 on documentation, licensing, tests, CI/CD and recent activity.
		</p>
	</footer>
</div>
