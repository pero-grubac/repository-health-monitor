import { describe, expect, it } from 'vitest';
import {
	DEFAULT_FILTERS,
	MAX_ISSUE_BODY,
	MAX_ISSUE_TITLE,
	canCreateGitHubIssue,
	issueTextChanged,
	issueTextProblem,
	issuesQueryString,
	pageInfo,
	type IssueFilters
} from './issues';

const filters = (extra: Partial<IssueFilters> = {}): IssueFilters => ({ ...DEFAULT_FILTERS, ...extra });

describe('issuesQueryString', () => {
	it('is empty for the defaults, so the common request has no query at all', () => {
		expect(issuesQueryString(filters())).toBe('');
	});

	it('includes only what differs from the defaults', () => {
		expect(issuesQueryString(filters({ state: 'closed' }))).toBe('?state=closed');
		expect(issuesQueryString(filters({ state: 'ignored' }))).toBe('?state=ignored');
		expect(issuesQueryString(filters({ state: 'ignored', repoId: 4 }))).toBe('?state=ignored&repoId=4');
		expect(issuesQueryString(filters({ severity: 'Critical' }))).toBe('?severity=Critical');
		expect(issuesQueryString(filters({ repoId: 12, check: 'readme' }))).toBe('?repoId=12&check=readme');
	});

	it('includes the page and page size only when they are not the defaults', () => {
		expect(issuesQueryString(filters({ page: 1 }))).toBe('');
		expect(issuesQueryString(filters({ page: 3 }))).toBe('?page=3');
		expect(issuesQueryString(filters({ pageSize: 50 }))).toBe('?pageSize=50');
	});

	it('combines everything', () => {
		const query = issuesQueryString(
			filters({ state: 'all', repoId: 5, severity: 'Warning', check: 'cicd', page: 2, pageSize: 10 })
		);

		expect(query).toBe('?state=all&repoId=5&severity=Warning&check=cicd&page=2&pageSize=10');
	});

	it('encodes values that need it', () => {
		expect(issuesQueryString(filters({ check: 'a&b c' }))).toBe('?check=a%26b+c');
	});

	it('treats a repository id of 0 as a real filter, not as "no filter"', () => {
		expect(issuesQueryString(filters({ repoId: 0 }))).toBe('?repoId=0');
	});
});

describe('pageInfo', () => {
	it('describes the first page', () => {
		expect(pageInfo(1, 25, 108)).toEqual({ from: 1, to: 25, pages: 5, hasPrevious: false, hasNext: true });
	});

	it('describes a middle page', () => {
		expect(pageInfo(3, 25, 108)).toEqual({ from: 51, to: 75, pages: 5, hasPrevious: true, hasNext: true });
	});

	it('describes a short last page', () => {
		expect(pageInfo(5, 25, 108)).toEqual({ from: 101, to: 108, pages: 5, hasPrevious: true, hasNext: false });
	});

	it('handles exactly full pages', () => {
		expect(pageInfo(2, 25, 50)).toEqual({ from: 26, to: 50, pages: 2, hasPrevious: true, hasNext: false });
	});

	it('handles no results without saying "1 to 0"', () => {
		expect(pageInfo(1, 25, 0)).toEqual({ from: 0, to: 0, pages: 1, hasPrevious: false, hasNext: false });
	});

	it('handles a single result', () => {
		expect(pageInfo(1, 25, 1)).toEqual({ from: 1, to: 1, pages: 1, hasPrevious: false, hasNext: false });
	});
});

describe('canCreateGitHubIssue', () => {
	const open = { closedAt: null, gitHubIssueNumber: null };

	it('applies to an open issue with no GitHub issue, when the server allows it', () => {
		expect(canCreateGitHubIssue(open, true)).toBe(true);
	});

	it('does not apply when the server has no issues token', () => {
		expect(canCreateGitHubIssue(open, false)).toBe(false);
	});

	it('does not apply once the problem is fixed', () => {
		expect(canCreateGitHubIssue({ ...open, closedAt: '2026-09-01T00:00:00Z' }, true)).toBe(false);
	});

	it('does not apply when a GitHub issue already exists, so it cannot be created twice', () => {
		expect(canCreateGitHubIssue({ ...open, gitHubIssueNumber: 12 }, true)).toBe(false);
	});
});

describe('issueTextProblem', () => {
	const ok = { title: 'README is missing', body: 'Some text' };

	it('accepts a title and a description', () => {
		expect(issueTextProblem(ok)).toBeNull();
	});

	it('accepts an empty description, which GitHub allows', () => {
		expect(issueTextProblem({ ...ok, body: '' })).toBeNull();
	});

	it('refuses a missing or blank title', () => {
		expect(issueTextProblem({ ...ok, title: '' })).toBe('Give the issue a title.');
		expect(issueTextProblem({ ...ok, title: '   ' })).toBe('Give the issue a title.');
	});

	it('allows text exactly at the limits and refuses one character over, saying by how much', () => {
		expect(issueTextProblem({ title: 't'.repeat(MAX_ISSUE_TITLE), body: 'b'.repeat(MAX_ISSUE_BODY) })).toBeNull();
		expect(issueTextProblem({ ...ok, title: 't'.repeat(MAX_ISSUE_TITLE + 1) })).toBe('The title can be at most 256 characters (it is 257).');
		expect(issueTextProblem({ ...ok, body: 'b'.repeat(MAX_ISSUE_BODY + 1) })).toBe('The description can be at most 65536 characters (it is 65537).');
	});
});

describe('issueTextChanged', () => {
	const original = { title: 'A', body: 'B' };

	it('is false for the same text and true when either part differs', () => {
		expect(issueTextChanged({ ...original }, original)).toBe(false);
		expect(issueTextChanged({ ...original, title: 'A2' }, original)).toBe(true);
		expect(issueTextChanged({ ...original, body: 'B\n\nmore' }, original)).toBe(true);
	});
});
