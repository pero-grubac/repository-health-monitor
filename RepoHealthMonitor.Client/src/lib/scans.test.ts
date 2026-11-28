import { describe, expect, it } from 'vitest';
import type { ScanResultRow } from '#lib/api/types.ts';
import { isInteresting, sortResults, summarizeResults } from './scans';

function row(name: string, extra: Partial<ScanResultRow> = {}): ScanResultRow {
	return {
		repositoryId: name.length,
		repositoryName: name,
		score: 50,
		status: 'Warning',
		change: 0,
		issuesOpened: 0,
		issuesClosed: 0,
		...extra
	};
}

describe('isInteresting', () => {
	it('is true for a score change or any issue opened or closed', () => {
		expect(isInteresting(row('a', { change: 3 }))).toBe(true);
		expect(isInteresting(row('a', { change: -3 }))).toBe(true);
		expect(isInteresting(row('a', { issuesOpened: 1 }))).toBe(true);
		expect(isInteresting(row('a', { issuesClosed: 2 }))).toBe(true);
	});

	it('is false for a repository that did not move', () => {
		expect(isInteresting(row('a'))).toBe(false);
		expect(isInteresting(row('a', { change: null }))).toBe(false);
	});
});

describe('sortResults', () => {
	it('puts what changed first (biggest drops, then gains), and the rest by name', () => {
		const sorted = sortResults([
			row('zulu'),
			row('gain', { change: 5 }),
			row('Alpha'),
			row('drop', { change: -8 }),
			row('small-drop', { change: -2 }),
			row('fixed-issue', { issuesClosed: 1 })
		]);

		expect(sorted.map((r) => r.repositoryName)).toEqual(['drop', 'small-drop', 'fixed-issue', 'gain', 'Alpha', 'zulu']);
	});

	it('breaks ties by name, ignoring case', () => {
		const sorted = sortResults([row('b', { change: -1 }), row('A', { change: -1 })]);

		expect(sorted.map((r) => r.repositoryName)).toEqual(['A', 'b']);
	});

	it('does not modify the array it is given', () => {
		const input = [row('b'), row('a', { change: 4 })];
		const copy = [...input];

		sortResults(input);

		expect(input).toEqual(copy);
	});

	it('copes with nothing', () => {
		expect(sortResults([])).toEqual([]);
	});
});

describe('summarizeResults', () => {
	it('counts up, down, unchanged and new repositories, and the issues', () => {
		const summary = summarizeResults([
			row('a', { change: 4, issuesClosed: 1 }),
			row('b', { change: -2, issuesOpened: 2 }),
			row('c', { change: 0 }),
			row('d', { change: 0 }),
			row('e', { change: null, issuesOpened: 5 })
		]);

		expect(summary).toEqual({ improved: 1, dropped: 1, unchanged: 2, first: 1, issuesOpened: 7, issuesClosed: 1 });
	});

	it('is all zeros for an empty run', () => {
		expect(summarizeResults([])).toEqual({ improved: 0, dropped: 0, unchanged: 0, first: 0, issuesOpened: 0, issuesClosed: 0 });
	});
});
