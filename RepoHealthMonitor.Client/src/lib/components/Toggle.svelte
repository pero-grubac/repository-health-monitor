<script lang="ts">
	interface Props {
		checked: boolean;
		/** What the switch controls, for screen readers. The visible text next to it, if any, is separate. */
		label: string;
		disabled?: boolean;
		onchange: (checked: boolean) => void;
	}

	let { checked, label, disabled = false, onchange }: Props = $props();
</script>

<button
	type="button"
	role="switch"
	aria-checked={checked}
	aria-label={label}
	{disabled}
	onclick={() => onchange(!checked)}
	class="relative inline-flex h-6 w-11 shrink-0 cursor-pointer items-center rounded-full border transition-colors disabled:cursor-not-allowed disabled:opacity-50 {checked
		? 'border-accent/40 bg-accent/30'
		: 'border-line-2 bg-surface-2'}"
>
	<span
		class="inline-block size-4 rounded-full transition-transform {checked ? 'translate-x-6 bg-accent' : 'translate-x-1 bg-muted'}"
		aria-hidden="true"
	></span>
</button>
