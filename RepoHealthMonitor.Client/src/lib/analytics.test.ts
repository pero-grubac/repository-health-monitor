import { describe, expect, it } from 'vitest';
import { PERIODS, barPercent, donutSegments } from './analytics';

const C = 100; // a convenient circumference

describe('donutSegments', () => {
	it('returns nothing when there is nothing to draw', () => {
		expect(donutSegments({ passing: 0, warning: 0, critical: 0, notScanned: 0 }, C)).toEqual([]);
	});

	it('splits the circle in proportion to the counts, in a fixed order', () => {
		const segments = donutSegments({ passing: 5, warning: 3, critical: 2, notScanned: 0 }, C);

		expect(segments.map((s) => s.key)).toEqual(['passing', 'warning', 'critical']);
		expect(segments.map((s) => s.share)).toEqual([0.5, 0.3, 0.2]);
		expect(segments[0].dash).toBe('50 50');
		expect(segments[1].dash).toBe('30 70');
	});

	it('starts each segment where the previous one ended', () => {
		const segments = donutSegments({ passing: 5, warning: 3, critical: 2, notScanned: 0 }, C);

		expect(segments.map((s) => s.offset)).toEqual([-0, -50, -80]);
	});

	it('leaves out empty segments, which could still paint a stray dot', () => {
		const segments = donutSegments({ passing: 0, warning: 4, critical: 0, notScanned: 0 }, C);

		expect(segments).toHaveLength(1);
		expect(segments[0].share).toBe(1);
		expect(segments[0].dash).toBe('100 0');
	});

	it('covers the whole circle exactly, whatever the counts', () => {
		const segments = donutSegments({ passing: 7, warning: 5, critical: 11, notScanned: 3 }, 251.3);
		const covered = segments.reduce((sum, s) => sum + s.share * 251.3, 0);

		expect(covered).toBeCloseTo(251.3, 6);
		expect(segments.reduce((sum, s) => sum + s.share, 0)).toBeCloseTo(1, 10);
	});

	it('includes repos that have not been scanned yet', () => {
		const segments = donutSegments({ passing: 1, warning: 0, critical: 0, notScanned: 1 }, C);

		expect(segments.map((s) => s.label)).toEqual(['Passing', 'Not scanned']);
	});
});

describe('barPercent', () => {
	it('is the value as a share of the maximum', () => {
		expect(barPercent(50, 100)).toBe(50);
		expect(barPercent(100, 100)).toBe(100);
	});

	it('stays within 0 and 100', () => {
		expect(barPercent(-5, 100)).toBe(0);
		expect(barPercent(150, 100)).toBe(100);
	});

	it('does not divide by zero', () => {
		expect(barPercent(10, 0)).toBe(0);
		expect(barPercent(0, 0)).toBe(0);
	});
});

describe('PERIODS', () => {
	it('only offers periods the API accepts (7 to 365 days), and includes the default', () => {
		for (const period of PERIODS) {
			expect(period.days).toBeGreaterThanOrEqual(7);
			expect(period.days).toBeLessThanOrEqual(365);
		}
		expect(PERIODS.map((p) => p.days)).toContain(56);
	});
});
