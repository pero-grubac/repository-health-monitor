<script lang="ts">
	import type { HealthStatus } from '#lib/api/types.ts';
	import { NEUTRAL_COLOR, STATUS_META } from '#lib/status.ts';

	interface Props {
		score: number | null;
		status: HealthStatus | null;
		/** Outer diameter in px. */
		size?: number;
		stroke?: number;
	}

	let { score, status, size = 56, stroke = 5 }: Props = $props();

	const radius = $derived((size - stroke) / 2);
	const circumference = $derived(2 * Math.PI * radius);
	const offset = $derived(circumference * (1 - (score ?? 0) / 100));
	const color = $derived(status ? STATUS_META[status].color : NEUTRAL_COLOR);
	const label = $derived(
		score === null ? 'Not scanned yet' : `Health score ${score} out of 100, ${status ?? ''}`.trim()
	);
</script>

<div
	class="relative shrink-0"
	style:width="{size}px"
	style:height="{size}px"
	role="img"
	aria-label={label}
>
	<svg width={size} height={size} viewBox="0 0 {size} {size}" class="-rotate-90" aria-hidden="true">
		<circle cx={size / 2} cy={size / 2} r={radius} fill="none" stroke="var(--color-line-2)" stroke-width={stroke} />
		{#if score !== null}
			<circle
				cx={size / 2}
				cy={size / 2}
				r={radius}
				fill="none"
				stroke={color}
				stroke-width={stroke}
				stroke-linecap="round"
				stroke-dasharray={circumference}
				stroke-dashoffset={offset}
				class="transition-[stroke-dashoffset] duration-700 ease-out"
			/>
		{/if}
	</svg>
	<span
		class="absolute inset-0 flex items-center justify-center font-mono font-bold"
		style:font-size="{Math.round(size * 0.3)}px"
		style:color={score === null ? 'var(--color-muted)' : color}
		aria-hidden="true"
	>
		{score ?? '—'}
	</span>
</div>
