import type { AdminRepo, Audience, VisibilityChange } from '#lib/api/types.ts';
import type { StatusFilter } from '#lib/repos.ts';

export type Visibility = 'public' | 'friends' | 'hidden' | 'private' | 'untracked';
export type VisibilityFilter = 'All' | Visibility;
export type SortKey = 'name' | 'score-asc' | 'score-desc' | 'issues' | 'change';

/**
 * Who can see a repository. A private one is only ever the admin's, so that is said first. Public wins over
 * friends-only, and an untracked repo is seen by nobody but the admin.
 */
export function visibilityOf(repo: Pick<AdminRepo, 'isPrivate' | 'isTracked' | 'isPublic' | 'isFriendVisible'>): Visibility {
	if (repo.isPrivate) return 'private';
	if (!repo.isTracked) return 'untracked';
	if (repo.isPublic) return 'public';
	if (repo.isFriendVisible) return 'friends';
	return 'hidden';
}

export const VISIBILITY_META: Record<Visibility, { label: string; description: string; badge: string; dot: string }> = {
	public: {
		label: 'Public',
		description: 'Everyone can see it',
		badge: 'border-accent/30 bg-accent/10 text-accent',
		dot: 'bg-accent'
	},
	friends: {
		label: 'Friends',
		description: 'Only people with a passcode',
		badge: 'border-info/40 bg-info/10 text-[#6ea1ff]',
		dot: 'bg-info'
	},
	hidden: {
		label: 'Hidden',
		description: 'Only you',
		badge: 'border-line-2 bg-surface-2 text-muted',
		dot: 'bg-muted'
	},
	private: {
		label: 'Private',
		description: 'Private on GitHub: only you can ever see it',
		badge: 'border-[#a78bfa]/40 bg-[#a78bfa]/10 text-[#c4b5fd]',
		dot: 'bg-[#a78bfa]'
	},
	untracked: {
		label: 'Untracked',
		description: 'Not scanned and only you can see it',
		badge: 'border-line-2 border-dashed text-muted',
		dot: 'bg-line-2'
	}
};

export const SORT_LABELS: Record<SortKey, string> = {
	name: 'Name',
	'score-asc': 'Score, lowest first',
	'score-desc': 'Score, highest first',
	issues: 'Most open issues',
	change: 'Biggest drop'
};

interface Filter {
	query: string;
	status: StatusFilter;
	visibility: VisibilityFilter;
}

/** Case-insensitive match on name, description and language, combined with the status and visibility filters. */
export function filterAdminRepos(repos: AdminRepo[], { query, status, visibility }: Filter): AdminRepo[] {
	const needle = query.trim().toLowerCase();

	return repos.filter((repo) => {
		if (status !== 'All' && repo.status !== status) return false;
		if (visibility !== 'All' && visibilityOf(repo) !== visibility) return false;
		if (!needle) return true;
		return [repo.name, repo.description, repo.language].some((f) => f?.toLowerCase().includes(needle));
	});
}

/** A new sorted array. Repositories without a score, or without a change, always go last. */
export function sortAdminRepos(repos: AdminRepo[], key: SortKey): AdminRepo[] {
	const byName = (a: AdminRepo, b: AdminRepo) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' });
	const nullsLast = (a: number | null, b: number | null, compare: (x: number, y: number) => number) => {
		if (a === null && b === null) return 0;
		if (a === null) return 1;
		if (b === null) return -1;
		return compare(a, b);
	};

	const sorted = [...repos];
	switch (key) {
		case 'name':
			return sorted.sort(byName);
		case 'score-asc':
			return sorted.sort((a, b) => nullsLast(a.score, b.score, (x, y) => x - y) || byName(a, b));
		case 'score-desc':
			return sorted.sort((a, b) => nullsLast(a.score, b.score, (x, y) => y - x) || byName(a, b));
		case 'issues':
			return sorted.sort((a, b) => b.openIssues - a.openIssues || byName(a, b));
		case 'change':
			return sorted.sort((a, b) => nullsLast(a.scoreChange, b.scoreChange, (x, y) => x - y) || byName(a, b));
	}
}

export function countByVisibility(repos: AdminRepo[]): Record<VisibilityFilter, number> {
	const counts: Record<VisibilityFilter, number> = { All: repos.length, public: 0, friends: 0, hidden: 0, private: 0, untracked: 0 };
	for (const repo of repos) counts[visibilityOf(repo)]++;
	return counts;
}

/** The lowest scored repositories that are actually scanned and tracked: where attention helps most. */
export function needingAttention(repos: AdminRepo[], count = 5): AdminRepo[] {
	return sortAdminRepos(
		repos.filter((r) => r.isTracked && r.score !== null),
		'score-asc'
	).slice(0, count);
}

// ---- changing visibility ------------------------------------------------------------------------------

export const AUDIENCES: Audience[] = ['Hidden', 'Friends', 'Public'];

export const AUDIENCE_META: Record<Audience, { label: string; description: string }> = {
	Hidden: { label: 'Hidden', description: 'Only you can see it' },
	Friends: { label: 'Friends', description: 'People with a passcode can see it' },
	Public: { label: 'Public', description: 'Everyone can see it' }
};

/** The audience a repository's flags describe, whether or not it is tracked. Public wins over friends-only. */
export function audienceOf(repo: Pick<AdminRepo, 'isPublic' | 'isFriendVisible'>): Audience {
	return repo.isPublic ? 'Public' : repo.isFriendVisible ? 'Friends' : 'Hidden';
}

/**
 * The repositories as they will be once a visibility change is saved, so the screen can update at once
 * and roll back if the save fails. It applies the same rule as the API: each audience is exactly one
 * state of the two flags, so a contradictory combination cannot appear. Returns new objects, never edits the input.
 */
export function applyVisibility(repos: AdminRepo[], ids: number[], change: VisibilityChange): AdminRepo[] {
	const chosen = new Set(ids);

	return repos.map((repo) => {
		if (!chosen.has(repo.id)) return repo;

		const next = { ...repo };
		// The API refuses to share a private repository, so it never appears shared here either.
		if (change.audience !== undefined && !repo.isPrivate) {
			next.isPublic = change.audience === 'Public';
			next.isFriendVisible = change.audience === 'Friends';
		}
		if (change.isTracked !== undefined) next.isTracked = change.isTracked;
		return next;
	});
}

/** The Visibility page with its search already filled in, so a link from one repository lands on that repository. */
export const visibilityLink = (repoName: string) => `/admin/visibility?search=${encodeURIComponent(repoName)}`;

/** Making something public or friends-only shares it. A private repository can never be shared. */
export const sharesWithOthers = (change: VisibilityChange) => change.audience === 'Public' || change.audience === 'Friends';

/** A sentence for what a bulk change will do, for the button label and the confirmation line. */
export function describeChange(count: number, change: VisibilityChange): string {
	const noun = count === 1 ? 'repository' : 'repositories';
	const parts: string[] = [];

	if (change.audience !== undefined) {
		parts.push(
			{ Public: 'make public', Friends: 'share with friends only', Hidden: 'hide' }[change.audience]
		);
	}
	if (change.isTracked !== undefined) parts.push(change.isTracked ? 'start scanning' : 'stop scanning');

	const action = parts.join(' and ');
	return `${action.charAt(0).toUpperCase()}${action.slice(1)} ${count} ${noun}`;
}
