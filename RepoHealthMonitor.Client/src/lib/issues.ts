import type { AdminIssue, IssueState, Severity } from '#lib/api/types.ts';

export interface IssueFilters {
	state: IssueState;
	repoId: number | null;
	severity: Severity | null;
	check: string | null;
	page: number;
	pageSize: number;
}

export const DEFAULT_PAGE_SIZE = 25;

export const DEFAULT_FILTERS: IssueFilters = {
	state: 'open',
	repoId: null,
	severity: null,
	check: null,
	page: 1,
	pageSize: DEFAULT_PAGE_SIZE
};

/**
 * The query string for the issues endpoint: only what differs from the defaults, so the common request
 * is just "/api/admin/issues" and URLs stay short and readable. The API takes severity in any case.
 */
export function issuesQueryString(filters: IssueFilters): string {
	const params = new URLSearchParams();
	if (filters.state !== DEFAULT_FILTERS.state) params.set('state', filters.state);
	if (filters.repoId !== null) params.set('repoId', String(filters.repoId));
	if (filters.severity !== null) params.set('severity', filters.severity);
	if (filters.check !== null) params.set('check', filters.check);
	if (filters.page !== DEFAULT_FILTERS.page) params.set('page', String(filters.page));
	if (filters.pageSize !== DEFAULT_FILTERS.pageSize) params.set('pageSize', String(filters.pageSize));

	const query = params.toString();
	return query ? `?${query}` : '';
}

export interface PageInfo {
	/** 1-based position of the first item shown, or 0 when there are none. */
	from: number;
	to: number;
	pages: number;
	hasPrevious: boolean;
	hasNext: boolean;
}

/** Where the current page sits within all results, for "26-50 of 108" and the previous / next buttons. */
export function pageInfo(page: number, pageSize: number, total: number): PageInfo {
	const pages = Math.max(1, Math.ceil(total / pageSize));
	const from = total === 0 ? 0 : (page - 1) * pageSize + 1;
	const to = Math.min(total, page * pageSize);

	return { from, to, pages, hasPrevious: page > 1, hasNext: page < pages };
}

/**
 * Whether the "create on GitHub" button applies: the server has an issues token, the problem is still open,
 * and no GitHub issue exists for it yet.
 */
export const canCreateGitHubIssue = (issue: Pick<AdminIssue, 'closedAt' | 'gitHubIssueNumber'>, enabled: boolean) =>
	enabled && issue.closedAt === null && issue.gitHubIssueNumber === null;

// ---- the text of a GitHub issue ----------------------------------------------------------------------

/** GitHub's own limits, which the API enforces too. */
export const MAX_ISSUE_TITLE = 256;
export const MAX_ISSUE_BODY = 65536;

export interface IssueText {
	title: string;
	body: string;
}

/** What is wrong with the text, in a sentence, or null when it can be posted. */
export function issueTextProblem(text: IssueText): string | null {
	if (text.title.trim() === '') return 'Give the issue a title.';
	if (text.title.length > MAX_ISSUE_TITLE) return `The title can be at most ${MAX_ISSUE_TITLE} characters (it is ${text.title.length}).`;
	if (text.body.length > MAX_ISSUE_BODY) return `The description can be at most ${MAX_ISSUE_BODY} characters (it is ${text.body.length}).`;
	return null;
}

/** Whether the admin has changed anything from the text the server proposed. */
export const issueTextChanged = (text: IssueText, original: IssueText) => text.title !== original.title || text.body !== original.body;
