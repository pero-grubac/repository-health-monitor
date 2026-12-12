<script lang="ts">
	import { Activity, Clock } from 'lucide-svelte';

	interface Props {
		slow: boolean;
		onretry: () => void;
	}

	let { slow, onretry }: Props = $props();
</script>

<!-- Fixed, so that later on it covers the page that is already there instead of landing below it. -->
<main class="fixed inset-0 z-50 flex flex-col items-center justify-center overflow-y-auto bg-bg px-4 py-8 text-center text-fg">
	<div class="flex items-center gap-3">
		<span class="flex size-10 items-center justify-center rounded-lg bg-accent text-black">
			<Activity class="size-5" strokeWidth={3} aria-hidden="true" />
		</span>
		<span class="font-mono text-lg font-bold">Repo<span class="text-accent">Health</span></span>
	</div>

	<div class="mt-10 w-full max-w-sm" role="status" aria-live="polite">
		<h1 class="font-mono text-base font-bold">Waking up the server</h1>
		<p class="mt-2 text-sm text-muted">
			The API runs on free hosting that sleeps when nobody is using it, so the first visit can take up to a minute.
		</p>

		<!-- The real progress is unknown, so the bar only estimates it: it eases towards the end over about a minute. -->
		<div class="mt-8 h-1 overflow-hidden rounded-full bg-line" role="progressbar" aria-label="Starting the server">
			<div class="bar h-full rounded-full bg-accent"></div>
		</div>

		{#if slow}
			<div class="mt-8 flex flex-col items-center rounded-xl border border-warn/30 bg-warn/5 px-5 py-5">
				<p class="inline-flex items-center gap-2 text-sm font-medium">
					<Clock class="size-4 shrink-0 text-warn" aria-hidden="true" /> This is taking longer than usual.
				</p>
				<p class="mt-1 text-xs text-muted">It keeps trying on its own, or you can ask again now.</p>
				<button
					type="button"
					onclick={onretry}
					class="mt-4 cursor-pointer rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted"
				>
					Retry
				</button>
			</div>
		{/if}
	</div>
</main>

<style>
	.bar {
		width: 0;
		animation: fill 60s cubic-bezier(0.1, 0.6, 0.3, 1) forwards;
	}

	@keyframes fill {
		to {
			width: 92%;
		}
	}

	/* No moving bar, and no made-up position either: a still, dimmed full one (the global rule would jump it to the end). */
	@media (prefers-reduced-motion: reduce) {
		.bar {
			animation: none;
			width: 100%;
			opacity: 0.4;
		}
	}
</style>
