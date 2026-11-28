import { describe, expect, it } from 'vitest';
import type { Check, Severity } from '#lib/api/types.ts';
import { checkState, pointsLost, sortChecks } from './checks';

function check(key: string, score: number, max: number, severity: Severity = 'Warning', passed = score === max): Check {
	return { key, name: key.toUpperCase(), passed, score, maxScore: max, severity, message: `${key} message` };
}

describe('checkState', () => {
	it('is pass, partial or fail', () => {
		expect(checkState(check('a', 25, 25))).toBe('pass');
		expect(checkState(check('a', 12, 25))).toBe('partial');
		expect(checkState(check('a', 0, 25))).toBe('fail');
	});

	it('trusts the passed flag for full marks', () => {
		expect(checkState(check('a', 10, 10, 'Info', true))).toBe('pass');
		expect(checkState(check('a', 10, 10, 'Info', false))).toBe('partial');
	});
});

describe('sortChecks', () => {
	const input = [
		check('gitignore', 10, 10),
		check('description', 0, 5, 'Info'),
		check('readme', 0, 25, 'Critical'),
		check('cicd', 0, 15, 'Warning'),
		check('tests', 10, 20, 'Warning'),
		check('license', 15, 15, 'Critical')
	];

	it('puts problems first, most severe first, then passing checks', () => {
		expect(sortChecks(input).map((c) => c.key)).toEqual([
			'readme', // critical
			'cicd', // warning, loses 15
			'tests', // warning, loses 10
			'description', // info
			'gitignore', // passing, original order
			'license'
		]);
	});

	it('breaks ties by points lost', () => {
		const sorted = sortChecks([check('small', 5, 10, 'Warning'), check('big', 0, 20, 'Warning')]);

		expect(sorted.map((c) => c.key)).toEqual(['big', 'small']);
	});

	it('does not modify the array it is given', () => {
		const copy = [...input];
		sortChecks(input);

		expect(input).toEqual(copy);
	});

	it('copes with nothing to sort', () => {
		expect(sortChecks([])).toEqual([]);
	});
});

describe('pointsLost', () => {
	it('adds up what is missing across all checks', () => {
		expect(pointsLost([check('a', 25, 25), check('b', 0, 15), check('c', 10, 20)])).toBe(25);
		expect(pointsLost([])).toBe(0);
	});
});
