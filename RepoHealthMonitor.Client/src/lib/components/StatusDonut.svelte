<script lang="ts">
	import type { Analytics } from '#lib/api/types.ts';
	import { donutSegments } from '#lib/analytics.ts';

	let { distribution, size = 168, stroke = 22 }: { distribution: Analytics['distribution']; size?: number; stroke?: number } = $props();

	const radius = $derived((size - stroke) / 2);
	const circumference = $derived(2 * Math.PI * radius);
	const segments = $derived(donutSegments(distribution, circumference));
	const total = $derived(segments.reduce((sum, s) => sum + s.count, 0));

	// Colour follows the status everywhere else in the app, and every segment is also named in the legend.
	const COLORS: Record<string, string> = {
		passing: 'var(--color-accent)',
		warning: 'var(--color-warn)',
		critical: 'var(--color-danger)',
		notScanned: 'var(--color-line-2)'
	};

	const summary = $derived(segments.map((s) => `${s.count} ${s.label.toLowerCase()}`).join(', '));
</script>

<!-- Stacked, so the legend has the full card width: beside the donut it wraps in a narrow card -->
<div class="flex flex-col items-center gap-6">
	<div class="relative shrink-0" style:width="{size}px" style:height="{size}px">
		<svg width={size} height={size} viewBox="0 0 {size} {size}" class="-rotate-90" role="img" aria-label={total === 0 ? 'No repositories' : `Repositories by status: ${summary}`}>
			<circle cx={size / 2} cy={size / 2} r={radius} fill="none" stroke="var(--color-line)" stroke-width={stroke} />
			{#each segments as segment (segment.key)}
				<circle
					cx={size / 2}
					cy={size / 2}
					r={radius}
					fill="none"
					stroke={COLORS[segment.key]}
					stroke-width={stroke}
					stroke-dasharray={segment.dash}
					stroke-dashoffset={segment.offset}
				/>
			{/each}
		</svg>
		<div class="absolute inset-0 flex flex-col items-center justify-center" aria-hidden="true">
			<span class="font-mono text-3xl font-bold">{total}</span>
			<span class="text-xs text-muted">repositories</span>
		</div>
	</div>

	<ul class="w-full min-w-0 space-y-2 text-sm">
		{#each segments as segment (segment.key)}
			<li class="flex items-center justify-between gap-4">
				<span class="flex items-center gap-2"><span class="size-2.5 shrink-0 rounded-full" style:background={COLORS[segment.key]} aria-hidden="true"></span>{segment.label}</span>
				<span class="font-mono whitespace-nowrap">{segment.count} <span class="text-xs text-muted">({Math.round(segment.share * 100)}%)</span></span>
			</li>
		{/each}
		{#if segments.length === 0}<li class="text-muted">No tracked repositories.</li>{/if}
	</ul>
</div>
