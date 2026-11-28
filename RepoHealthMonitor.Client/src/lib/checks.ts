import type { Check, Severity } from '#lib/api/types.ts';

export type CheckState = 'pass' | 'partial' | 'fail';

const SEVERITY_RANK: Record<Severity, number> = { Critical: 3, Warning: 2, Info: 1 };

/** Full marks, some marks, or none. The check's own `passed` flag decides full marks. */
export function checkState(check: Check): CheckState {
	if (check.passed) return 'pass';
	return check.score > 0 ? 'partial' : 'fail';
}

/**
 * Problems first, worst first: by severity, then by how many points are being lost.
 * Passing checks follow, in their original order. Does not change the array it is given.
 */
export function sortChecks(checks: Check[]): Check[] {
	const problems = checks
		.filter((c) => !c.passed)
		.sort(
			(a, b) =>
				SEVERITY_RANK[b.severity] - SEVERITY_RANK[a.severity] ||
				b.maxScore - b.score - (a.maxScore - a.score)
		);
	return [...problems, ...checks.filter((c) => c.passed)];
}

export function pointsLost(checks: Check[]): number {
	return checks.reduce((sum, c) => sum + (c.maxScore - c.score), 0);
}
