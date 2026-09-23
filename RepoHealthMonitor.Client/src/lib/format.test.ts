import { describe, expect, it } from 'vitest';
import { asSentence, formatDate, formatDateTime, formatRelative, languageColor, safeExternalUrl } from './format';

const NOW = new Date('2026-06-10T12:00:00Z');
const ago = (seconds: number) => new Date(NOW.getTime() - seconds * 1000).toISOString();

describe('formatRelative', () => {
	it('says never for a missing date', () => {
		expect(formatRelative(null, NOW)).toBe('never');
	});

	it('says just now for the last few seconds', () => {
		expect(formatRelative(ago(5), NOW)).toBe('just now');
		expect(formatRelative(ago(44), NOW)).toBe('just now');
	});

	it('uses minutes, hours and days', () => {
		expect(formatRelative(ago(5 * 60), NOW)).toBe('5 minutes ago');
		expect(formatRelative(ago(3 * 3600), NOW)).toBe('3 hours ago');
		expect(formatRelative(ago(3 * 86400), NOW)).toBe('3 days ago');
	});

	it('says yesterday rather than 1 day ago', () => {
		expect(formatRelative(ago(86400), NOW)).toBe('yesterday');
	});

	it('switches to a plain date after a month', () => {
		expect(formatRelative('2026-04-01T12:00:00Z', NOW)).toMatch(/Apr\s+1,\s+2026/);
	});

	it('handles a date slightly in the future without breaking', () => {
		expect(formatRelative(new Date(NOW.getTime() + 10_000).toISOString(), NOW)).toBe('just now');
	});
});

describe('formatDate', () => {
	it('formats in the requested time zone', () => {
		expect(formatDate('2026-06-01T23:30:00Z', 'UTC')).toBe('Jun 1, 2026');
	});
});

describe('formatDateTime', () => {
	it('shows the date and the 24-hour time in the requested zone', () => {
		expect(formatDateTime('2026-06-01T20:56:00Z', 'UTC')).toMatch(/Jun\s+1,\s+2026,?\s+20:56/);
	});

	it('uses midnight as 00, not 24', () => {
		expect(formatDateTime('2026-06-01T00:05:00Z', 'UTC')).toContain('00:05');
	});
});

describe('asSentence', () => {
	it('adds a full stop when the text has none', () => {
		expect(asSentence('Could not reach the server')).toBe('Could not reach the server.');
	});

	it('leaves text that already ends like a sentence alone', () => {
		expect(asSentence('At least one check must stay enabled.')).toBe('At least one check must stay enabled.');
		expect(asSentence('Is that right?')).toBe('Is that right?');
		expect(asSentence('Done!')).toBe('Done!');
	});

	it('ignores surrounding whitespace', () => {
		expect(asSentence('  Not found  ')).toBe('Not found.');
	});
});

describe('languageColor', () => {
	it('knows common languages and falls back to a neutral colour', () => {
		expect(languageColor('Dart')).toBe('#00b4ab');
		expect(languageColor('Brainfuck')).toBe('#8b93a3');
		expect(languageColor(null)).toBe('#8b93a3');
	});
});

describe('safeExternalUrl', () => {
	it('allows only github.com, never another site or a look-alike', () => {
		for (const bad of [
			'https://evil.example/pero-grubac/x',
			'https://github.com.evil.example/x',
			'https://evil.example/github.com/x',
			'https://github.com@evil.example/x',
			'https://user:pw@github.com/x',
			'https://github.com:8443/x',
			'https://gist.github.com/x',
			'//github.com/x',
			'data:text/html,<b>hi</b>',
			''
		])
			expect(safeExternalUrl(bad), bad).toBeNull();
	});

	it('allows https URLs only', () => {
		expect(safeExternalUrl('https://github.com/pero-grubac/x')).toBe('https://github.com/pero-grubac/x');
		expect(safeExternalUrl('http://github.com/x')).toBeNull();
		expect(safeExternalUrl('javascript:alert(1)')).toBeNull();
		expect(safeExternalUrl('not a url')).toBeNull();
	});
});
