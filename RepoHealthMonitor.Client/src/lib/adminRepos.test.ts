import { describe, expect, it } from 'vitest';
import type { AdminRepo, HealthStatus } from '#lib/api/types.ts';
import {
	applyVisibility,
	audienceOf,
	countByVisibility,
	describeChange,
	filterAdminRepos,
	needingAttention,
	sharesWithOthers,
	sortAdminRepos,
	visibilityLink,
	visibilityOf
} from './adminRepos';

function repo(name: string, extra: Partial<AdminRepo> = {}): AdminRepo {
	const score = extra.score === undefined ? 50 : extra.score;
	const status: HealthStatus | null =
		score === null ? null : score >= 70 ? 'Passing' : score >= 50 ? 'Warning' : 'Critical';
	return {
		id: name.length,
		name,
		description: null,
		language: null,
		htmlUrl: `https://github.com/pero-grubac/${name}`,
		score,
		status,
		lastScannedAt: null,
		isFork: false,
		isArchived: false,
		isPrivate: false,
		isTracked: true,
		isPublic: false,
		isFriendVisible: false,
		openIssues: 0,
		scoreChange: null,
		...extra
	};
}

describe('visibilityOf', () => {
	it('is public, friends, hidden or untracked', () => {
		expect(visibilityOf(repo('a', { isPublic: true }))).toBe('public');
		expect(visibilityOf(repo('a', { isFriendVisible: true }))).toBe('friends');
		expect(visibilityOf(repo('a'))).toBe('hidden');
		expect(visibilityOf(repo('a', { isTracked: false }))).toBe('untracked');
	});

	it('lets public win over friends-only', () => {
		expect(visibilityOf(repo('a', { isPublic: true, isFriendVisible: true }))).toBe('public');
	});

	it('treats an untracked repo as untracked whatever its flags say', () => {
		expect(visibilityOf(repo('a', { isTracked: false, isPublic: true, isFriendVisible: true }))).toBe('untracked');
	});
});

describe('filterAdminRepos', () => {
	const repos = [
		repo('Alpha', { score: 90, isPublic: true, description: 'Tracks assets', language: 'Dart' }),
		repo('Beta', { score: 60, isFriendVisible: true }),
		repo('Gamma', { score: 20 }),
		repo('Delta', { score: null, isTracked: false })
	];
	const all = { query: '', status: 'All' as const, visibility: 'All' as const };

	it('returns everything without filters', () => {
		expect(filterAdminRepos(repos, all)).toHaveLength(4);
	});

	it('filters by visibility', () => {
		expect(filterAdminRepos(repos, { ...all, visibility: 'hidden' }).map((r) => r.name)).toEqual(['Gamma']);
		expect(filterAdminRepos(repos, { ...all, visibility: 'untracked' }).map((r) => r.name)).toEqual(['Delta']);
	});

	it('filters by status and by search, and combines them', () => {
		expect(filterAdminRepos(repos, { ...all, status: 'Critical' }).map((r) => r.name)).toEqual(['Gamma']);
		expect(filterAdminRepos(repos, { ...all, query: 'DART' }).map((r) => r.name)).toEqual(['Alpha']);
		expect(
			filterAdminRepos(repos, { query: 'a', status: 'Warning', visibility: 'friends' }).map((r) => r.name)
		).toEqual(['Beta']);
	});
});

describe('sortAdminRepos', () => {
	const repos = [
		repo('charlie', { score: 60, openIssues: 1, scoreChange: 5 }),
		repo('Alpha', { score: 90, openIssues: 4, scoreChange: -8 }),
		repo('bravo', { score: null, openIssues: 4, scoreChange: null }),
		repo('delta', { score: 20, openIssues: 0, scoreChange: -2 })
	];
	const names = (sorted: AdminRepo[]) => sorted.map((r) => r.name);

	it('sorts by name ignoring case', () => {
		expect(names(sortAdminRepos(repos, 'name'))).toEqual(['Alpha', 'bravo', 'charlie', 'delta']);
	});

	it('sorts by score, with unscored repos last in both directions', () => {
		expect(names(sortAdminRepos(repos, 'score-asc'))).toEqual(['delta', 'charlie', 'Alpha', 'bravo']);
		expect(names(sortAdminRepos(repos, 'score-desc'))).toEqual(['Alpha', 'charlie', 'delta', 'bravo']);
	});

	it('sorts by open issues, ties by name', () => {
		expect(names(sortAdminRepos(repos, 'issues'))).toEqual(['Alpha', 'bravo', 'charlie', 'delta']);
	});

	it('puts the biggest drop first and repos without a change last', () => {
		expect(names(sortAdminRepos(repos, 'change'))).toEqual(['Alpha', 'delta', 'charlie', 'bravo']);
	});

	it('never modifies the array it is given', () => {
		const copy = [...repos];
		sortAdminRepos(repos, 'score-asc');
		expect(repos).toEqual(copy);
	});
});

describe('countByVisibility', () => {
	it('counts each kind and the total', () => {
		const counts = countByVisibility([
			repo('a', { isPublic: true }),
			repo('b', { isPublic: true }),
			repo('c', { isFriendVisible: true }),
			repo('d'),
			repo('e', { isTracked: false })
		]);

		expect(counts).toEqual({ All: 5, public: 2, friends: 1, hidden: 1, private: 0, untracked: 1 });
	});
});

describe('needingAttention', () => {
	it('returns the lowest scored tracked repos, skipping untracked and unscanned ones', () => {
		const repos = [
			repo('ok', { score: 80 }),
			repo('bad', { score: 10 }),
			repo('worse', { score: 5 }),
			repo('fork', { score: 1, isTracked: false }),
			repo('fresh', { score: null }),
			repo('meh', { score: 40 })
		];

		expect(needingAttention(repos, 3).map((r) => r.name)).toEqual(['worse', 'bad', 'meh']);
	});
});

describe('audienceOf', () => {
	it('is Hidden, Friends or Public from the two flags, and Public wins', () => {
		expect(audienceOf(repo('a'))).toBe('Hidden');
		expect(audienceOf(repo('a', { isFriendVisible: true }))).toBe('Friends');
		expect(audienceOf(repo('a', { isPublic: true }))).toBe('Public');
		expect(audienceOf(repo('a', { isPublic: true, isFriendVisible: true }))).toBe('Public');
	});

	it('does not care whether the repo is tracked (that is a separate switch)', () => {
		expect(audienceOf(repo('a', { isPublic: true, isTracked: false }))).toBe('Public');
	});
});

describe('applyVisibility', () => {
	// The server stores each audience as exactly one state of the two flags. This must match it.
	it.each([
		['Public', true, false],
		['Friends', false, true],
		['Hidden', false, false]
	] as const)('%s sets isPublic=%s and isFriendVisible=%s, replacing whatever was there', (audience, isPublic, isFriend) => {
		const start = [repo('a', { id: 1, isPublic: true, isFriendVisible: true })];

		const [result] = applyVisibility(start, [1], { audience });

		expect(result.isPublic).toBe(isPublic);
		expect(result.isFriendVisible).toBe(isFriend);
	});

	it('changes only the chosen repositories', () => {
		const repos = [repo('a', { id: 1 }), repo('b', { id: 2 }), repo('c', { id: 3 })];

		const result = applyVisibility(repos, [1, 3], { audience: 'Public' });

		expect(result.map((r) => r.isPublic)).toEqual([true, false, true]);
	});

	it('changes tracking without touching the audience, and the other way round', () => {
		const start = [repo('a', { id: 1, isPublic: true })];

		expect(applyVisibility(start, [1], { isTracked: false })[0]).toMatchObject({ isTracked: false, isPublic: true });
		expect(applyVisibility(start, [1], { audience: 'Hidden' })[0]).toMatchObject({ isTracked: true, isPublic: false });
	});

	it('applies both in one change', () => {
		const [result] = applyVisibility([repo('a', { id: 1, isTracked: false })], [1], { audience: 'Friends', isTracked: true });

		expect(result).toMatchObject({ isTracked: true, isPublic: false, isFriendVisible: true });
	});

	it('never edits the objects it is given, so a failed save can roll back to them', () => {
		const original = repo('a', { id: 1 });
		const snapshot = JSON.stringify(original);

		applyVisibility([original], [1], { audience: 'Public', isTracked: false });

		expect(JSON.stringify(original)).toBe(snapshot);
	});

	it('leaves untouched repositories as the very same objects', () => {
		const untouched = repo('b', { id: 2 });

		const result = applyVisibility([repo('a', { id: 1 }), untouched], [1], { audience: 'Public' });

		expect(result[1]).toBe(untouched);
	});

	it('ignores ids that are not in the list', () => {
		const result = applyVisibility([repo('a', { id: 1 })], [99], { audience: 'Public' });

		expect(result[0].isPublic).toBe(false);
	});
});

describe('describeChange', () => {
	it('says what a change will do, in the right number', () => {
		expect(describeChange(1, { audience: 'Public' })).toBe('Make public 1 repository');
		expect(describeChange(5, { audience: 'Friends' })).toBe('Share with friends only 5 repositories');
		expect(describeChange(2, { audience: 'Hidden' })).toBe('Hide 2 repositories');
		expect(describeChange(3, { isTracked: false })).toBe('Stop scanning 3 repositories');
		expect(describeChange(3, { isTracked: true })).toBe('Start scanning 3 repositories');
	});

	it('joins an audience and tracking change', () => {
		expect(describeChange(2, { audience: 'Public', isTracked: true })).toBe('Make public and start scanning 2 repositories');
	});
});

describe('private repositories', () => {
	it('are private whatever else is true of them, so the admin is never told they could be shared', () => {
		expect(visibilityOf(repo('a', { isPrivate: true }))).toBe('private');
		expect(visibilityOf(repo('a', { isPrivate: true, isTracked: false }))).toBe('private');
		// Not a state the API produces, but if it ever arrived the screen must still say private.
		expect(visibilityOf(repo('a', { isPrivate: true, isPublic: true }))).toBe('private');
	});

	it('are counted and filtered as their own group', () => {
		const repos = [repo('a', { isPrivate: true }), repo('b', { isPublic: true }), repo('cc')];

		expect(countByVisibility(repos)).toEqual({ All: 3, public: 1, friends: 0, hidden: 1, private: 1, untracked: 0 });
		expect(filterAdminRepos(repos, { query: '', status: 'All', visibility: 'private' }).map((r) => r.name)).toEqual(['a']);
	});

	it('are left alone by an optimistic audience change, since the API would refuse it', () => {
		const secret = repo('a', { id: 1, isPrivate: true });
		const open = repo('bb', { id: 2 });

		const [afterSecret, afterOpen] = applyVisibility([secret, open], [1, 2], { audience: 'Public' });

		expect(afterSecret.isPublic).toBe(false);
		expect(afterSecret.isFriendVisible).toBe(false);
		expect(afterOpen.isPublic).toBe(true);
	});

	it('can still be stopped or started', () => {
		const [after] = applyVisibility([repo('a', { id: 1, isPrivate: true })], [1], { isTracked: false });

		expect(after.isTracked).toBe(false);
	});

	it('are what makes a change count as sharing', () => {
		expect(sharesWithOthers({ audience: 'Public' })).toBe(true);
		expect(sharesWithOthers({ audience: 'Friends' })).toBe(true);
		expect(sharesWithOthers({ audience: 'Hidden' })).toBe(false);
		expect(sharesWithOthers({ isTracked: true })).toBe(false);
	});
});

describe('visibilityLink', () => {
	it('opens Visibility searching for the repository', () => {
		expect(visibilityLink('devkit')).toBe('/admin/visibility?search=devkit');
	});

	it('escapes what would break the address, so any repository name arrives whole', () => {
		expect(visibilityLink('a b&c=d')).toBe('/admin/visibility?search=a%20b%26c%3Dd');
		expect(new URL(visibilityLink('a b&c=d'), 'http://x').searchParams.get('search')).toBe('a b&c=d');
	});
});
