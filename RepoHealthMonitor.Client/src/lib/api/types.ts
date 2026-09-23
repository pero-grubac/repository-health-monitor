// Mirrors the API's DTOs (RepoHealthMonitor.Api/Dtos). Keep in step when a DTO changes.

export type HealthStatus = 'Passing' | 'Warning' | 'Critical';

export interface PublicRepo {
	id: number;
	name: string;
	description: string | null;
	language: string | null;
	htmlUrl: string;
	/** Null until the repository has been scanned. */
	score: number | null;
	status: HealthStatus | null;
	lastScannedAt: string | null;
}

export interface PublicSummary {
	repositoryCount: number;
	/** Null when no visible repository has a score yet. */
	averageScore: number | null;
	passing: number;
	warning: number;
	critical: number;
	lastScanAt: string | null;
}

export interface PublicReposResponse {
	summary: PublicSummary;
	repos: PublicRepo[];
}

export interface ScorePoint {
	scannedAt: string;
	score: number;
}

export interface PublicRepoDetail {
	repo: PublicRepo;
	/** Oldest first, at most 12 points. */
	history: ScorePoint[];
}

// ---- friend view ----------------------------------------------------------------------------------

export type Severity = 'Info' | 'Warning' | 'Critical';

export interface FriendRepo extends PublicRepo {
	openIssues: number;
}

export interface FriendSummary {
	repositoryCount: number;
	averageScore: number | null;
	passing: number;
	warning: number;
	critical: number;
	openIssues: number;
	lastScanAt: string | null;
}

export interface FriendReposResponse {
	summary: FriendSummary;
	repos: FriendRepo[];
}

/** One check from a repository's latest scan. */
export interface Check {
	key: string;
	name: string;
	passed: boolean;
	score: number;
	maxScore: number;
	severity: Severity;
	message: string;
}

export interface Issue {
	id: number;
	checkKey: string;
	checkName: string;
	severity: Severity;
	title: string;
	openedAt: string;
	closedAt: string | null;
}

export interface FriendRepoDetail {
	repo: FriendRepo;
	checks: Check[];
	openIssues: Issue[];
	recentlyClosed: Issue[];
	history: ScorePoint[];
}

// ---- admin ----------------------------------------------------------------------------------------

export interface AdminRepo extends PublicRepo {
	isFork: boolean;
	isArchived: boolean;
	/** Private on GitHub: only the admin can ever see it, and it cannot be shared. */
	isPrivate: boolean;
	isTracked: boolean;
	isPublic: boolean;
	isFriendVisible: boolean;
	openIssues: number;
	/** Score now minus the score of the scan before; null with fewer than two scans. */
	scoreChange: number | null;
}

export interface AdminReposSummary {
	total: number;
	tracked: number;
	public: number;
	friendsOnly: number;
	/** Tracked and hidden by choice: public on GitHub, but not shared. */
	hidden: number;
	/** Tracked and private on GitHub. */
	private: number;
	averageScore: number | null;
	passing: number;
	warning: number;
	critical: number;
	openIssues: number;
	lastScanAt: string | null;
}

export interface AdminReposResponse {
	summary: AdminReposSummary;
	repos: AdminRepo[];
}

export interface AdminRepoDetail {
	repo: AdminRepo;
	checks: Check[];
	openIssues: Issue[];
	recentlyClosed: Issue[];
	history: ScorePoint[];
}

export type ScanStatus = 'Running' | 'Completed' | 'Failed';
export type ScanTrigger = 'Scheduled' | 'Manual';

export interface ScanRun {
	id: number;
	trigger: ScanTrigger;
	status: ScanStatus;
	startedAt: string;
	finishedAt: string | null;
	seconds: number | null;
	repositoriesScanned: number;
	repositoriesFailed: number;
	errorMessage: string | null;
	averageScore: number | null;
	averageChange: number | null;
}

export interface StartedScan {
	runId: number;
}

export interface TrendPoint {
	runId: number;
	at: string;
	averageScore: number;
	repositoriesScanned: number;
}

export interface Analytics {
	days: number;
	from: string;
	to: string;
	averageScore: number | null;
	averageScoreChange: number | null;
	totalScans: number;
	issuesOpened: number;
	issuesClosed: number;
	mostImproved: { repositoryId: number; name: string; change: number } | null;
	trend: TrendPoint[];
	distribution: { passing: number; warning: number; critical: number; notScanned: number };
	repoScores: { id: number; name: string; score: number; status: HealthStatus }[];
}

// ---- admin: issues, scan detail, checks -----------------------------------------------------------

/** Open = still failing and not ignored. Ignored = still failing but ignored. Closed = fixed. */
export type IssueState = 'open' | 'closed' | 'ignored' | 'all';

export interface AdminIssue {
	id: number;
	repositoryId: number;
	repositoryName: string;
	checkKey: string;
	checkName: string;
	severity: Severity;
	title: string;
	openedAt: string;
	closedAt: string | null;
	/** When it was ignored. Ignored issues are left out of every list and count. */
	ignoredAt: string | null;
	/** The repository is scanned. The issues of one that is not are only listed when that repository is asked for. */
	repositoryTracked: boolean;
	/** The number of the issue created on GitHub from this one, if there is one. */
	gitHubIssueNumber: number | null;
	gitHubIssueUrl: string | null;
	/** The app has a suggested fix for this kind of problem. It may still turn out not to fit this repository. */
	fixAvailable: boolean;
	/** The draft pull request opened from this issue's suggested fix, if any. */
	pullRequestNumber: number | null;
	pullRequestUrl: string | null;
}

export interface IssuesSummary {
	open: number;
	critical: number;
	warning: number;
	info: number;
	closedLast30Days: number;
	/** Open issues that are ignored. */
	ignored: number;
}

export interface AdminIssuesResponse {
	summary: IssuesSummary;
	items: AdminIssue[];
	/** All issues matching the filters, across every page. */
	total: number;
	page: number;
	pageSize: number;
	/** An issues token is set on the server, so issues can be created on GitHub. */
	canCreateOnGitHub: boolean;
	/** A fixes token is set on the server, so a suggested fix can be opened as a draft pull request. */
	canOpenPullRequests: boolean;
}

export interface ScanResultRow {
	repositoryId: number;
	repositoryName: string;
	score: number;
	status: HealthStatus;
	change: number | null;
	issuesOpened: number;
	issuesClosed: number;
}

export interface ScanRunDetail {
	run: ScanRun;
	results: ScanResultRow[];
}

/** A check the scanner runs, with its weight and severity before any rules change them. */
export interface CheckInfo {
	key: string;
	name: string;
	defaultMaxScore: number;
	defaultSeverity: Severity;
}

// ---- admin: rules, visibility, passcodes ----------------------------------------------------------

export type Audience = 'Hidden' | 'Friends' | 'Public';

/** How one check is switched, weighted and rated. Null weight or severity means the checker's default. */
export interface CheckSetting {
	enabled: boolean;
	maxScore: number | null;
	severity: Severity | null;
}

export interface RuleSet {
	minReadmeLength: number;
	inactiveAfterDays: number;
	requiredReadmeSections: string[];
	/** By check key. A check that is not listed keeps its defaults. */
	checks: Record<string, CheckSetting>;
}

export interface RulesResponse {
	rules: RuleSet;
	availableSections: string[];
	overrides: { repositoryId: number; repositoryName: string }[];
}

export interface RepoRulesResponse {
	/** True when the repository has its own rules, false when it follows the global ones. */
	isCustom: boolean;
	/** What the next scan will use for this repository. */
	rules: RuleSet;
	globalRules: RuleSet;
}

export interface VisibilityChange {
	audience?: Audience;
	isTracked?: boolean;
}

export interface VisibilityResult {
	id: number;
	isTracked: boolean;
	audience: Audience;
}

export interface BulkVisibilityResult {
	updated: number;
	repos: VisibilityResult[];
}

export type PasscodeStatus = 'Active' | 'Expired' | 'Revoked';

export interface Passcode {
	id: number;
	label: string;
	createdAt: string;
	expiresAt: string;
	lastUsedAt: string | null;
	redeemCount: number;
	status: PasscodeStatus;
}

/** The only response that ever contains the plaintext code. */
export interface CreatedPasscode {
	id: number;
	label: string;
	code: string;
	expiresAt: string;
}

// ---- admin: reports -------------------------------------------------------------------------------

export type ReportKind = 'Week' | 'Month';

export interface ReportRepo {
	id: number;
	name: string;
	audience: Audience;
	isPrivate: boolean;
	score: number | null;
	previousScore: number | null;
	change: number | null;
	status: HealthStatus | null;
	openIssues: number;
	criticalIssues: number;
	lastScannedAt: string | null;
}

export interface ReportMover {
	repositoryId: number;
	name: string;
	score: number;
	change: number;
}

export interface Report {
	/** `end` is exclusive: the first instant of the next period. */
	period: { kind: ReportKind; start: string; end: string; isComplete: boolean };
	/** A day inside the period before this one, ready to send back as `date`. */
	previousStart: string;
	/** Null while the next period has not begun. */
	nextStart: string | null;
	scansCompleted: number;
	averageScore: number | null;
	previousAverageScore: number | null;
	averageChange: number | null;
	issues: { opened: number; closed: number; openAtEnd: number; criticalAtEnd: number };
	distribution: { passing: number; warning: number; critical: number; notScanned: number };
	improved: ReportMover[];
	declined: ReportMover[];
	repos: ReportRepo[];
}

// ---- admin: suggested fixes -----------------------------------------------------------------------

/** A new file, or text added to the end of one that exists. Nothing is ever replaced. */
export type FixAction = 'Create' | 'Append';

export interface FixFile {
	path: string;
	action: FixAction;
	/** The whole file for `Create`; only the text to add for `Append`. */
	content: string;
	explanation: string;
	/** False for files the app never writes to a repository (the CI workflow): they can only be copied. */
	canCommit: boolean;
}

export interface PullRequestDraft {
	title: string;
	body: string;
	branch: string;
}

export interface FixPreview {
	available: boolean;
	/** Why there is no suggestion, when there is not. */
	reason: string | null;
	summary: string;
	files: FixFile[];
	/** A repository description drawn from the README. It is a setting on GitHub, so it can only be copied. */
	suggestedDescription: string | null;
	pullRequest: PullRequestDraft | null;
	canOpenPullRequest: boolean;
	pullRequestNumber: number | null;
	pullRequestUrl: string | null;
}

export interface OpenedPullRequest {
	number: number;
	url: string;
}
