<script lang="ts">
	import type { Audience } from '#lib/api/types.ts';
	import { AUDIENCES, AUDIENCE_META } from '#lib/adminRepos.ts';

	interface Props {
		value: Audience;
		/** What this picker sets, for screen readers, e.g. the repository name. */
		label: string;
		disabled?: boolean;
		onchange: (audience: Audience) => void;
	}

	let { value, label, disabled = false, onchange }: Props = $props();

	const TONE: Record<Audience, string> = {
		Hidden: 'bg-surface-2 text-fg',
		Friends: 'bg-info/20 text-[#8db4ff]',
		Public: 'bg-accent/15 text-accent'
	};

	/** Arrow keys move between the three choices, like any radio group. */
	function onkeydown(event: KeyboardEvent) {
		const step = event.key === 'ArrowRight' || event.key === 'ArrowDown' ? 1 : event.key === 'ArrowLeft' || event.key === 'ArrowUp' ? -1 : 0;
		if (step === 0 || disabled) return;

		event.preventDefault();
		const next = AUDIENCES[(AUDIENCES.indexOf(value) + step + AUDIENCES.length) % AUDIENCES.length];
		onchange(next);
		// Focus follows the selection.
		(event.currentTarget as HTMLElement)
			.closest('[role="radiogroup"]')
			?.querySelector<HTMLElement>(`[data-audience="${next}"]`)
			?.focus();
	}
</script>

<div
	role="radiogroup"
	aria-label="Who can see {label}"
	class="flex w-full overflow-hidden rounded-lg border border-line-2 {disabled ? 'opacity-60' : ''}"
>
	{#each AUDIENCES as audience (audience)}
		<button
			type="button"
			role="radio"
			aria-checked={value === audience}
			tabindex={value === audience ? 0 : -1}
			data-audience={audience}
			title={AUDIENCE_META[audience].description}
			{disabled}
			onclick={() => value !== audience && onchange(audience)}
			{onkeydown}
			class="flex-1 cursor-pointer px-3 py-1.5 text-center text-xs font-medium transition-colors disabled:cursor-not-allowed {value === audience
				? TONE[audience]
				: 'text-muted hover:text-fg'}"
		>
			{AUDIENCE_META[audience].label}
		</button>
	{/each}
</div>
