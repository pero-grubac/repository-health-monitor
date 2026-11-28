import { apiGet, apiSend } from './client';
import type {
	AdminIssue,
	AdminIssuesResponse,
	FixAction,
	FixPreview,
	OpenedPullRequest,
	BulkVisibilityResult,
	CreatedPasscode,
	Passcode,
	RepoRulesResponse,
	RuleSet,
	RulesResponse,
	VisibilityChange,
	VisibilityResult,
	AdminRepoDetail,
	AdminReposResponse,
	Analytics,
	Report,
	ReportKind,
	CheckInfo,
	ScanRun,
	ScanRunDetail,
	StartedScan
} from './types';
import { reportQuery } from '#lib/reports.ts';
import type { IssueFilters, IssueText } from '#lib/issues.ts';
import { issuesQueryString } from '#lib/issues.ts';

export const getAdminRepos = (signal?: AbortSignal) =>
	apiGet<AdminReposResponse>('/api/admin/repos', signal);

export const getAdminRepo = (id: number, signal?: AbortSignal) =>
	apiGet<AdminRepoDetail>(`/api/admin/repos/${id}`, signal);

export const getScans = (limit = 30, signal?: AbortSignal) =>
	apiGet<ScanRun[]>(`/api/admin/scans?limit=${limit}`, signal);

/** One run, with per-repo results. Also how to follow a scan that was just started. */
export const getScan = (id: number, signal?: AbortSignal) =>
	apiGet<ScanRunDetail>(`/api/admin/scans/${id}`, signal);

export const getIssues = (filters: IssueFilters, signal?: AbortSignal) =>
	apiGet<AdminIssuesResponse>(`/api/admin/issues${issuesQueryString(filters)}`, signal);

export const getChecks = (signal?: AbortSignal) => apiGet<CheckInfo[]>('/api/admin/checks', signal);

/** Starts a scan in the background. Rejects with a 409 ApiError when one is already running. */
export const startScan = () => apiSend<StartedScan>('POST', '/api/admin/scans');

export const getAnalytics = (days = 56, signal?: AbortSignal) =>
	apiGet<Analytics>(`/api/admin/analytics?days=${days}`, signal);

// ---- rules -----------------------------------------------------------------------------------------

export const getRules = (signal?: AbortSignal) => apiGet<RulesResponse>('/api/admin/rules', signal);

export const saveRules = (rules: RuleSet) => apiSend<RuleSet>('PUT', '/api/admin/rules', rules);

export const getRepoRules = (id: number, signal?: AbortSignal) =>
	apiGet<RepoRulesResponse>(`/api/admin/rules/repos/${id}`, signal);

export const saveRepoRules = (id: number, rules: RuleSet) =>
	apiSend<RuleSet>('PUT', `/api/admin/rules/repos/${id}`, rules);

/** Back to the global rules. */
export const resetRepoRules = (id: number) => apiSend('DELETE', `/api/admin/rules/repos/${id}`);

// ---- visibility ------------------------------------------------------------------------------------

export const setVisibility = (id: number, change: VisibilityChange) =>
	apiSend<VisibilityResult>('PUT', `/api/admin/repos/${id}/visibility`, change);

/** The same change for several repositories, all or none. */
export const setVisibilityBulk = (ids: number[], change: VisibilityChange) =>
	apiSend<BulkVisibilityResult>('PUT', '/api/admin/repos/visibility', { ids, ...change });

// ---- passcodes -------------------------------------------------------------------------------------

export const getPasscodes = (signal?: AbortSignal) => apiGet<Passcode[]>('/api/admin/passcodes', signal);

export const createPasscode = (label: string, hours: number) =>
	apiSend<CreatedPasscode>('POST', '/api/admin/passcodes', { label, hours });

export const revokePasscode = (id: number) => apiSend('DELETE', `/api/admin/passcodes/${id}`);

export const getReport = (kind: ReportKind, date: string | null, signal?: AbortSignal) =>
	apiGet<Report>(`/api/admin/reports?${reportQuery(kind, date)}`, signal);

/** The text the issue would be posted with, to show and let the admin change. Nothing is sent to GitHub. */
export const getGitHubIssueDraft = (id: number, signal?: AbortSignal) =>
	apiGet<IssueText>(`/api/admin/issues/${id}/github/draft`, signal);

/** Creates the issue on GitHub with this text. Asking again for the same issue returns the one that exists. */
export const createGitHubIssue = (id: number, text: IssueText) => apiSend<AdminIssue>('POST', `/api/admin/issues/${id}/github`, text);

/** The fix the app suggests for an issue, exactly as it would be committed. Nothing is written to GitHub. */
export const getFixPreview = (id: number, signal?: AbortSignal) => apiGet<FixPreview>(`/api/admin/issues/${id}/fix`, signal);

export interface OpenPullRequestRequest {
	title: string;
	body: string;
	files: { path: string; action: FixAction; content: string }[];
}

/** Opens the fix as a DRAFT pull request on a new branch. Asking again for the same issue returns the one that exists. */
export const openFixPullRequest = (id: number, request: OpenPullRequestRequest) =>
	apiSend<OpenedPullRequest>('POST', `/api/admin/issues/${id}/fix/pull-request`, request);

/**
 * Ignores an issue, or stops ignoring it. Ignored issues leave every list and count and are not opened again by a scan.
 * It does not change the score.
 */
export const setIssueIgnored = (id: number, ignored: boolean) => apiSend<AdminIssue>('PUT', `/api/admin/issues/${id}/ignored`, { ignored });
