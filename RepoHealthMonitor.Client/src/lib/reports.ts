import type { Report, ReportKind, ReportRepo } from '#lib/api/types.ts';
import type { Visibility } from '#lib/adminRepos.ts';

export const KINDS: { kind: ReportKind; label: string }[] = [
	{ kind: 'Week', label: 'Weekly' },
	{ kind: 'Month', label: 'Monthly' }
];

const DAY_MS = 24 * 60 * 60 * 1000;

const parts = (iso: string, options: Intl.DateTimeFormatOptions) =>
	new Intl.DateTimeFormat('en', { ...options, timeZone: 'UTC' }).format(new Date(iso));

/**
 * The period as a person would say it: "14–20 Sep 2026", "28 Sep – 4 Oct 2026", "September 2026".
 * The API's end is exclusive, so the last day shown is the day before it. Everything is read in UTC, the way
 * the API cuts periods, so the label never disagrees with the numbers.
 */
export function periodTitle(period: Report['period']): string {
	if (period.kind === 'Month') return parts(period.start, { month: 'long', year: 'numeric' });

	const lastDay = new Date(new Date(period.end).getTime() - DAY_MS).toISOString();
	const [startDay, startMonth, startYear] = [
		parts(period.start, { day: 'numeric' }),
		parts(period.start, { month: 'short' }),
		parts(period.start, { year: 'numeric' })
	];
	const [endDay, endMonth, endYear] = [
		parts(lastDay, { day: 'numeric' }),
		parts(lastDay, { month: 'short' }),
		parts(lastDay, { year: 'numeric' })
	];

	if (startYear !== endYear) return `${startDay} ${startMonth} ${startYear} – ${endDay} ${endMonth} ${endYear}`;
	if (startMonth !== endMonth) return `${startDay} ${startMonth} – ${endDay} ${endMonth} ${endYear}`;
	return `${startDay}–${endDay} ${endMonth} ${endYear}`;
}

/** "this week" / "last month": how the report refers to its own and the neighbouring period. */
export const periodWord = (kind: ReportKind) => (kind === 'Week' ? 'week' : 'month');

/** The query string the API takes. No date means the current period. */
export function reportQuery(kind: ReportKind, date: string | null): string {
	const query = new URLSearchParams({ period: kind.toLowerCase() });
	if (date) query.set('date', date);
	return query.toString();
}

/** Where the CSV of a report is downloaded from. A plain link works: the session cookie goes with it. */
export const reportCsvUrl = (kind: ReportKind, date: string | null) => `/api/admin/reports/export.csv?${reportQuery(kind, date)}`;

/** The sentence under the average score. */
export function averageHint(change: number | null, kind: ReportKind): string {
	const word = periodWord(kind);
	if (change === null) return `Nothing from last ${word} to compare with`;
	if (change === 0) return `Same as last ${word}`;
	return `${change > 0 ? '+' : ''}${change} on last ${word}`;
}

/** Green for up, red for down, grey for no change or nothing to compare. */
export const changeTone = (change: number | null) => (change === null || change === 0 ? 'text-muted' : change > 0 ? 'text-accent' : 'text-danger');

/** The report table only shows tracked repositories, so a row's audience, or its privacy, says who sees it. */
export function reportVisibility(repo: Pick<ReportRepo, 'audience' | 'isPrivate'>): Exclude<Visibility, 'untracked'> {
	if (repo.isPrivate) return 'private';
	return repo.audience === 'Public' ? 'public' : repo.audience === 'Friends' ? 'friends' : 'hidden';
}
