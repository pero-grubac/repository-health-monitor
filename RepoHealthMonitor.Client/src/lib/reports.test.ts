import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Report } from '#lib/api/types.ts';
import { averageHint, changeTone, periodTitle, periodWord, reportCsvUrl, reportQuery, reportVisibility } from './reports';

const week = (start: string, end: string): Report['period'] => ({ kind: 'Week', start, end, isComplete: true });

describe('periodTitle', () => {
	afterEach(() => vi.unstubAllEnvs());

	it('shows a week inside one month as a day range', () => {
		expect(periodTitle(week('2026-09-14T00:00:00+00:00', '2026-09-21T00:00:00+00:00'))).toBe('14–20 Sep 2026');
	});

	it('names both months when a week crosses one', () => {
		expect(periodTitle(week('2026-09-28T00:00:00+00:00', '2026-10-05T00:00:00+00:00'))).toBe('28 Sep – 4 Oct 2026');
	});

	it('names both years when a week crosses New Year', () => {
		expect(periodTitle(week('2026-12-28T00:00:00+00:00', '2027-01-04T00:00:00+00:00'))).toBe('28 Dec 2026 – 3 Jan 2027');
	});

	it('shows a month by name', () => {
		expect(periodTitle({ kind: 'Month', start: '2026-09-01T00:00:00+00:00', end: '2026-10-01T00:00:00+00:00', isComplete: false })).toBe(
			'September 2026'
		);
	});

	it('reads dates in UTC, so a viewer in another time zone sees the same days as the numbers', () => {
		// Midnight UTC is still the evening before in the Americas; the title must not slip back a day.
		vi.stubEnv('TZ', 'America/Los_Angeles');
		expect(periodTitle(week('2026-09-14T00:00:00+00:00', '2026-09-21T00:00:00+00:00'))).toBe('14–20 Sep 2026');
	});

	it('does not lose the last day when the end is exactly midnight', () => {
		expect(periodTitle(week('2026-08-31T00:00:00+00:00', '2026-09-07T00:00:00+00:00'))).toBe('31 Aug – 6 Sep 2026');
	});
});

describe('reportQuery and reportCsvUrl', () => {
	it('sends the period in lower case, as the API reads it', () => {
		expect(reportQuery('Week', null)).toBe('period=week');
		expect(reportQuery('Month', null)).toBe('period=month');
	});

	it('adds the date only when one was chosen', () => {
		expect(reportQuery('Month', '2026-08-01')).toBe('period=month&date=2026-08-01');
	});

	it('points the download at the same period', () => {
		expect(reportCsvUrl('Week', '2026-09-07')).toBe('/api/admin/reports/export.csv?period=week&date=2026-09-07');
	});
});

describe('averageHint', () => {
	it('compares with the period before', () => {
		expect(averageHint(3, 'Week')).toBe('+3 on last week');
		expect(averageHint(-2, 'Month')).toBe('-2 on last month');
	});

	it('says so when nothing changed', () => {
		expect(averageHint(0, 'Week')).toBe('Same as last week');
	});

	it('says so when there is nothing to compare with', () => {
		expect(averageHint(null, 'Month')).toBe('Nothing from last month to compare with');
	});
});

describe('small helpers', () => {
	it('colours a change by its direction', () => {
		expect(changeTone(4)).toBe('text-accent');
		expect(changeTone(-4)).toBe('text-danger');
		expect(changeTone(0)).toBe('text-muted');
		expect(changeTone(null)).toBe('text-muted');
	});

	it('maps every audience to a visibility, and words to a period', () => {
		expect(reportVisibility({ audience: 'Public', isPrivate: false })).toBe('public');
		expect(reportVisibility({ audience: 'Friends', isPrivate: false })).toBe('friends');
		expect(reportVisibility({ audience: 'Hidden', isPrivate: false })).toBe('hidden');
		expect(reportVisibility({ audience: 'Hidden', isPrivate: true })).toBe('private');
		expect(periodWord('Week')).toBe('week');
		expect(periodWord('Month')).toBe('month');
	});
});
