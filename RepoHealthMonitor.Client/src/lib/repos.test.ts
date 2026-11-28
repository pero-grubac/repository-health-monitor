import { describe, expect, it } from 'vitest';
import type { HealthStatus, PublicRepo } from '#lib/api/types.ts';
import { countByStatus, filterRepos, scoreChange } from './repos';

function repo(name: string, status: HealthStatus | null, extra: Partial<PublicRepo> = {}): PublicRepo {
	return {
		id: name.length,
		name,
		description: null,
		language: null,
		htmlUrl: `https://github.com/pero-grubac/${name}`,
		score: status === null ? null : 50,
		status,
		lastScannedAt: null,
		...extra
	};
}

const repos = [
	repo('AssetManager', 'Passing', { description: 'Track company assets', language: 'Dart' }),
	repo('Snake', 'Critical', { description: 'Classic game', language: 'Java' }),
	repo('devkit', 'Warning'),
	repo('fresh', null)
];

describe('filterRepos', () => {
	it('returns everything for an empty query and All', () => {
		expect(filterRepos(repos, '', 'All')).toHaveLength(4);
		expect(filterRepos(repos, '   ', 'All')).toHaveLength(4);
	});

	it('matches name, description and language case-insensitively', () => {
		expect(filterRepos(repos, 'SNAKE', 'All').map((r) => r.name)).toEqual(['Snake']);
		expect(filterRepos(repos, 'company', 'All').map((r) => r.name)).toEqual(['AssetManager']);
		expect(filterRepos(repos, 'dart', 'All').map((r) => r.name)).toEqual(['AssetManager']);
	});

	it('filters by status', () => {
		expect(filterRepos(repos, '', 'Critical').map((r) => r.name)).toEqual(['Snake']);
	});

	it('combines query and status', () => {
		expect(filterRepos(repos, 'snake', 'Passing')).toEqual([]);
	});

	it('keeps unscanned repos out of every status filter except All', () => {
		expect(filterRepos(repos, 'fresh', 'All')).toHaveLength(1);
		expect(filterRepos(repos, 'fresh', 'Passing')).toHaveLength(0);
	});

	it('does not choke on missing descriptions', () => {
		expect(filterRepos(repos, 'zzz', 'All')).toEqual([]);
	});
});

describe('countByStatus', () => {
	it('counts each status and the total, ignoring unscanned repos in the buckets', () => {
		expect(countByStatus(repos)).toEqual({ All: 4, Passing: 1, Warning: 1, Critical: 1 });
	});

	it('is all zeros for no repos', () => {
		expect(countByStatus([])).toEqual({ All: 0, Passing: 0, Warning: 0, Critical: 0 });
	});
});

describe('scoreChange', () => {
	const point = (score: number) => ({ scannedAt: '2026-06-01T08:00:00Z', score });

	it('is the difference between the last two scans', () => {
		expect(scoreChange([point(40), point(55), point(70)])).toBe(15);
		expect(scoreChange([point(80), point(70)])).toBe(-10);
		expect(scoreChange([point(70), point(70)])).toBe(0);
	});

	it('is null when there is nothing to compare', () => {
		expect(scoreChange([])).toBeNull();
		expect(scoreChange([point(70)])).toBeNull();
	});
});
