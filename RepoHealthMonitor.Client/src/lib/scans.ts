import type { ScanResultRow } from '#lib/api/types.ts';

/** A repository that moved, or had issues opened or closed, in this run. */
export function isInteresting(result: ScanResultRow): boolean {
	return (result.change !== null && result.change !== 0) || result.issuesOpened > 0 || result.issuesClosed > 0;
}

/**
 * The results of one run with what changed first: biggest drops, then smaller drops, then gains,
 * and the repositories that did not move after them by name. A new array; the input is untouched.
 */
export function sortResults(results: ScanResultRow[]): ScanResultRow[] {
	const byName = (a: ScanResultRow, b: ScanResultRow) =>
		a.repositoryName.localeCompare(b.repositoryName, undefined, { sensitivity: 'base' });

	const moved = results.filter(isInteresting).sort((a, b) => (a.change ?? 0) - (b.change ?? 0) || byName(a, b));
	const still = results.filter((r) => !isInteresting(r)).sort(byName);
	return [...moved, ...still];
}

export interface RunSummary {
	improved: number;
	dropped: number;
	unchanged: number;
	/** Repositories with no earlier scan to compare with. */
	first: number;
	issuesOpened: number;
	issuesClosed: number;
}

/** The one-line story of a run: how many repositories went up, down or stayed, and issues opened and closed. */
export function summarizeResults(results: ScanResultRow[]): RunSummary {
	const summary: RunSummary = { improved: 0, dropped: 0, unchanged: 0, first: 0, issuesOpened: 0, issuesClosed: 0 };

	for (const r of results) {
		if (r.change === null) summary.first++;
		else if (r.change > 0) summary.improved++;
		else if (r.change < 0) summary.dropped++;
		else summary.unchanged++;

		summary.issuesOpened += r.issuesOpened;
		summary.issuesClosed += r.issuesClosed;
	}
	return summary;
}
