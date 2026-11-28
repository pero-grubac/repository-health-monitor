import type { Analytics } from '#lib/api/types.ts';

export interface Period {
	days: number;
	label: string;
}

/** The choices offered for how far back analytics looks. The API accepts 7 to 365 days. */
export const PERIODS: Period[] = [
	{ days: 28, label: '4 weeks' },
	{ days: 56, label: '8 weeks' },
	{ days: 182, label: '6 months' },
	{ days: 365, label: '1 year' }
];

export const DEFAULT_PERIOD_DAYS = 56;

export interface DonutSegment {
	key: string;
	label: string;
	count: number;
	/** Fraction of the whole, 0..1. */
	share: number;
	/** SVG stroke-dasharray for this segment on a circle of the given circumference. */
	dash: string;
	/** SVG stroke-dashoffset that places the segment after the ones before it. */
	offset: number;
}

interface Slice {
	key: string;
	label: string;
	count: number;
}

/**
 * The status distribution as donut segments. Segments with a count of zero are left out, since a
 * zero-length arc can still paint a dot. Returns nothing when there is nothing to draw.
 */
export function donutSegments(distribution: Analytics['distribution'], circumference: number): DonutSegment[] {
	const slices: Slice[] = [
		{ key: 'passing', label: 'Passing', count: distribution.passing },
		{ key: 'warning', label: 'Warning', count: distribution.warning },
		{ key: 'critical', label: 'Critical', count: distribution.critical },
		{ key: 'notScanned', label: 'Not scanned', count: distribution.notScanned }
	];
	const total = slices.reduce((sum, s) => sum + s.count, 0);
	if (total === 0) return [];

	let used = 0;
	return slices
		.filter((s) => s.count > 0)
		.map((s) => {
			const share = s.count / total;
			const length = share * circumference;
			// A dash pattern of "length, rest" starting `used` along the circle.
			const segment: DonutSegment = {
				...s,
				share,
				dash: `${length} ${circumference - length}`,
				offset: -used
			};
			used += length;
			return segment;
		});
}

/** Bar width as a percentage of the largest value, never negative or over 100. */
export function barPercent(value: number, max: number): number {
	if (max <= 0) return 0;
	return Math.min(100, Math.max(0, (value / max) * 100));
}
