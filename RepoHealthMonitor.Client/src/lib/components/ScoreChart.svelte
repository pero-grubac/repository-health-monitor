<script lang="ts">
	import type { HealthStatus, ScorePoint } from '#lib/api/types.ts';
	import { formatDate } from '#lib/format.ts';
	import { STATUS_META } from '#lib/status.ts';

	interface Props {
		points: ScorePoint[];
		status: HealthStatus | null;
		/** Overrides the status colour, for a chart that is not about one repository's status. */
		color?: string;
	}

	let { points, status, color: colorOverride }: Props = $props();

	// SVG ids are global to the page. A shared id would make a second chart quietly reuse the first one's
	// gradient (and its colour), so each chart gets its own.
	const uid = $props.id();
	const gradientId = `${uid}-area`;

	// Drawn at the real width of its container, not scaled from a fixed drawing, so the axis text
	// stays the same readable size on a phone as on a desktop.
	let measured = $state(600);

	// The vertical scale is always 0..100, so a small change never looks like a crash.
	const H = 180;
	const PAD = { top: 12, right: 16, bottom: 28, left: 34 };
	const W = $derived(Math.max(measured, 240));
	const innerW = $derived(W - PAD.left - PAD.right);
	const innerH = H - PAD.top - PAD.bottom;

	const color = $derived(colorOverride ?? (status ? STATUS_META[status].color : 'var(--color-muted)'));

	const coords = $derived(
		points.map((p, i) => ({
			x: PAD.left + (points.length === 1 ? innerW / 2 : (i / (points.length - 1)) * innerW),
			y: PAD.top + (1 - p.score / 100) * innerH,
			point: p
		}))
	);

	const line = $derived(coords.map((c) => `${c.x},${c.y}`).join(' '));
	const area = $derived(
		coords.length > 1
			? `${coords[0].x},${PAD.top + innerH} ${line} ${coords[coords.length - 1].x},${PAD.top + innerH}`
			: ''
	);

	const summary = $derived(
		points.length === 0
			? 'No score history yet'
			: `Score history: ${points.map((p) => `${formatDate(p.scannedAt)} ${p.score}`).join(', ')}`
	);
</script>

<!--
	The drawing is positioned absolutely so it takes no part in sizing its container: the page decides the
	width, the chart follows. Otherwise a wide drawing would hold the container open and never shrink back.
-->
<div bind:clientWidth={measured} class="relative w-full" style:height="{H}px">
	<svg width={W} height={H} viewBox="0 0 {W} {H}" class="absolute top-0 left-0" role="img" aria-label={summary}>
		<defs>
			<linearGradient id={gradientId} x1="0" y1="0" x2="0" y2="1">
				<stop offset="0%" stop-color={color} stop-opacity="0.25" />
				<stop offset="100%" stop-color={color} stop-opacity="0" />
			</linearGradient>
		</defs>

		{#each [0, 50, 100] as tick (tick)}
			{@const y = PAD.top + (1 - tick / 100) * innerH}
			<line x1={PAD.left} x2={W - PAD.right} y1={y} y2={y} stroke="var(--color-line)" stroke-width="1" />
			<text x={PAD.left - 8} y={y + 4} text-anchor="end" fill="var(--color-muted)" font-size="11" font-family="var(--font-mono)">
				{tick}
			</text>
		{/each}

		{#if coords.length > 1}
			<polygon points={area} fill="url(#{gradientId})" />
			<polyline points={line} fill="none" stroke={color} stroke-width="2.5" stroke-linejoin="round" stroke-linecap="round" />
		{/if}

		<!-- Keyed by position: two scans can share a timestamp, and the points never reorder. -->
		{#each coords as c, i (i)}
			<circle cx={c.x} cy={c.y} r="4" fill="var(--color-bg)" stroke={color} stroke-width="2.5">
				<title>{formatDate(c.point.scannedAt)}: {c.point.score}</title>
			</circle>
		{/each}

		{#if coords.length > 0}
			<text x={coords[0].x} y={H - 6} text-anchor={coords.length === 1 ? 'middle' : 'start'} fill="var(--color-muted)" font-size="11">
				{formatDate(coords[0].point.scannedAt)}
			</text>
		{/if}
		{#if coords.length > 1}
			<text x={coords[coords.length - 1].x} y={H - 6} text-anchor="end" fill="var(--color-muted)" font-size="11">
				{formatDate(coords[coords.length - 1].point.scannedAt)}
			</text>
		{/if}
	</svg>
</div>
