<script lang="ts">
	interface Props {
		label: string;
		value: string | number;
		/** Small text after the value, e.g. "/100". */
		suffix?: string;
		/** Tailwind text colour class for the value. */
		tone?: string;
		/** A line under the value, e.g. "+3 vs previous scan". */
		hint?: string | null;
		/** Tailwind text colour class for the hint. */
		hintTone?: string;
	}

	let { label, value, suffix, tone = 'text-fg', hint = null, hintTone = 'text-muted' }: Props = $props();
</script>

<div class="rounded-xl border border-line bg-surface p-5">
	<dt class="text-xs font-medium tracking-wider text-muted uppercase">{label}</dt>
	<dd class="mt-2 font-mono text-3xl font-bold {tone}">
		{value}{#if suffix}<span class="ml-1 text-sm font-normal text-muted">{suffix}</span>{/if}
	</dd>
	{#if hint}<p class="mt-1 text-xs {hintTone}">{hint}</p>{/if}
</div>
