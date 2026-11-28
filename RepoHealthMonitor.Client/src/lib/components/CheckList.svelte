<script lang="ts">
	import { CircleAlert, CircleCheck, CircleX } from 'lucide-svelte';
	import type { Check } from '#lib/api/types.ts';
	import { checkState, sortChecks } from '#lib/checks.ts';
	import { SEVERITY_META } from '#lib/status.ts';

	let { checks }: { checks: Check[] } = $props();

	const sorted = $derived(sortChecks(checks));

	// Icon and colour always come with a text state, so nothing depends on colour alone.
	const STATE = {
		pass: { icon: CircleCheck, tone: 'text-accent', label: 'Passed' },
		partial: { icon: CircleAlert, tone: 'text-warn', label: 'Partly met' },
		fail: { icon: CircleX, tone: 'text-danger', label: 'Failed' }
	} as const;
</script>

<ul class="divide-y divide-line">
	{#each sorted as check (check.key)}
		{@const state = STATE[checkState(check)]}
		<li class="flex items-start gap-3 py-4 first:pt-0 last:pb-0">
			<state.icon class="mt-0.5 size-5 shrink-0 {state.tone}" aria-hidden="true" />
			<span class="sr-only">{state.label}:</span>

			<div class="min-w-0 flex-1">
				<div class="flex flex-wrap items-center gap-x-3 gap-y-1">
					<h3 class="font-mono text-sm font-bold">{check.name}</h3>
					{#if !check.passed}
						<span
							class="rounded-full border px-2 py-px font-mono text-[10px] font-bold tracking-wide uppercase {SEVERITY_META[check.severity].badge}"
						>
							{SEVERITY_META[check.severity].label}
						</span>
					{/if}
				</div>
				<p class="mt-1 text-sm text-muted">{check.message}</p>
			</div>

			<p class="shrink-0 font-mono text-sm {state.tone}">
				{check.score}<span class="text-muted">/{check.maxScore}</span>
			</p>
		</li>
	{/each}
</ul>
