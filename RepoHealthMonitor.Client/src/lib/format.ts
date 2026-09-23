const MINUTE = 60;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

const relative = new Intl.RelativeTimeFormat('en', { numeric: 'auto' });

/** "just now", "3 hours ago", "yesterday". Falls back to a date after a month. */
export function formatRelative(iso: string | null, now: Date = new Date()): string {
	if (!iso) return 'never';

	const seconds = Math.round((new Date(iso).getTime() - now.getTime()) / 1000);
	const abs = Math.abs(seconds);

	if (abs < 45) return 'just now';
	if (abs < HOUR) return relative.format(Math.round(seconds / MINUTE), 'minute');
	if (abs < DAY) return relative.format(Math.round(seconds / HOUR), 'hour');
	if (abs < 30 * DAY) return relative.format(Math.round(seconds / DAY), 'day');
	return formatDate(iso);
}

export function formatDate(iso: string, timeZone?: string): string {
	return new Intl.DateTimeFormat('en', {
		year: 'numeric',
		month: 'short',
		day: 'numeric',
		timeZone
	}).format(new Date(iso));
}

/** "Sep 19, 2026, 20:56": the moment a scan started, where a relative time would be too vague. */
export function formatDateTime(iso: string, timeZone?: string): string {
	return new Intl.DateTimeFormat('en', {
		year: 'numeric',
		month: 'short',
		day: 'numeric',
		hour: '2-digit',
		minute: '2-digit',
		hourCycle: 'h23',
		timeZone
	}).format(new Date(iso));
}

/** Makes sure a message ends like a sentence, so another can follow it. Leaves ".", "!" and "?" alone. */
export function asSentence(text: string): string {
	const trimmed = text.trim();
	return /[.!?]$/.test(trimmed) ? trimmed : `${trimmed}.`;
}

/** Dot colours GitHub uses for the most common languages. */
const LANGUAGE_COLORS: Record<string, string> = {
	Dart: '#00b4ab',
	JavaScript: '#f1e05a',
	TypeScript: '#3178c6',
	Java: '#b07219',
	'C#': '#178600',
	'C++': '#f34b7d',
	C: '#8a8a8a',
	Python: '#3572a5',
	HTML: '#e34c26',
	CSS: '#663399',
	Go: '#00add8',
	Kotlin: '#a97bff',
	Rust: '#dea584',
	Svelte: '#ff3e00',
	Shell: '#89e051',
	PHP: '#4f5d95'
};

export function languageColor(language: string | null): string {
	return (language && LANGUAGE_COLORS[language]) || '#8b93a3';
}

/**
 * Only ever link out to github.com, whatever the API says. Every link the app shows (a repository, an issue, a pull request) is
 * on GitHub, so anything else is wrong, and a link elsewhere would be a way to send the owner to a look-alike page.
 */
export function safeExternalUrl(url: string): string | null {
	try {
		const parsed = new URL(url);
		const ok = parsed.protocol === 'https:' && parsed.hostname === 'github.com' && parsed.port === '' && parsed.username === '' && parsed.password === '';
		return ok ? url : null;
	} catch {
		return null;
	}
}
