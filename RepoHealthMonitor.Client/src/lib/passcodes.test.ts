import { describe, expect, it } from 'vitest';
import type { Passcode, PasscodeStatus } from '#lib/api/types.ts';
import { LIFETIMES, labelError, shareMessage, sortPasscodes } from './passcodes';

function passcode(label: string, status: PasscodeStatus, createdAt: string): Passcode {
	return { id: label.length, label, status, createdAt, expiresAt: '2026-07-01T00:00:00Z', lastUsedAt: null, redeemCount: 0 };
}

describe('sortPasscodes', () => {
	it('puts active passcodes first, then the rest, each group newest first', () => {
		const sorted = sortPasscodes([
			passcode('old-active', 'Active', '2026-06-01T00:00:00Z'),
			passcode('revoked-new', 'Revoked', '2026-06-09T00:00:00Z'),
			passcode('new-active', 'Active', '2026-06-08T00:00:00Z'),
			passcode('expired', 'Expired', '2026-06-05T00:00:00Z')
		]);

		expect(sorted.map((p) => p.label)).toEqual(['new-active', 'old-active', 'revoked-new', 'expired']);
	});

	it('does not modify the array it is given', () => {
		const input = [passcode('a', 'Expired', '2026-06-01T00:00:00Z'), passcode('b', 'Active', '2026-06-02T00:00:00Z')];
		const copy = [...input];

		sortPasscodes(input);

		expect(input).toEqual(copy);
	});
});

describe('labelError', () => {
	it('accepts a normal label, and trims before measuring', () => {
		expect(labelError('Anna (recruiter)')).toBeNull();
		expect(labelError(`  ${'x'.repeat(60)}  `)).toBeNull();
	});

	it('rejects an empty or blank label', () => {
		expect(labelError('')).toBeTruthy();
		expect(labelError('   ')).toBeTruthy();
	});

	it('rejects a label over 60 characters, the limit the API enforces', () => {
		expect(labelError('x'.repeat(61))).toBeTruthy();
	});
});

describe('LIFETIMES', () => {
	it('only offers lifetimes the API accepts (1 to 720 hours), shortest first, without duplicates', () => {
		const hours = LIFETIMES.map((l) => l.hours);

		expect(Math.min(...hours)).toBeGreaterThanOrEqual(1);
		expect(Math.max(...hours)).toBeLessThanOrEqual(720);
		expect(hours).toEqual([...new Set(hours)].sort((a, b) => a - b));
	});
});

describe('shareMessage', () => {
	const message = shareMessage('K7QM-2XPD-9RTA-4WNC', 'https://health.example.com', '2026-06-03T10:00:00Z', 'UTC');

	it('contains the code exactly once, and the login address built from the site', () => {
		expect(message.split('K7QM-2XPD-9RTA-4WNC')).toHaveLength(2);
		expect(message).toContain('https://health.example.com/friends/login');
	});

	it('says until when it works', () => {
		expect(message).toMatch(/until Jun\s+3,\s+2026,?\s+10:00/);
	});
});
