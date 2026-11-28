import type { Passcode, PasscodeStatus } from '#lib/api/types.ts';
import { formatDateTime } from '#lib/format.ts';

export interface Lifetime {
	hours: number;
	label: string;
}

/** The lifetimes offered when creating a passcode. The API accepts 1 to 720 hours (30 days). */
export const LIFETIMES: Lifetime[] = [
	{ hours: 1, label: '1 hour' },
	{ hours: 6, label: '6 hours' },
	{ hours: 24, label: '1 day' },
	{ hours: 72, label: '3 days' },
	{ hours: 168, label: '1 week' },
	{ hours: 720, label: '30 days' }
];

export const DEFAULT_LIFETIME_HOURS = 24;
export const MAX_LABEL_LENGTH = 60;

export const STATUS_META: Record<PasscodeStatus, { label: string; badge: string; dot: string }> = {
	Active: { label: 'Active', badge: 'border-accent/30 bg-accent/10 text-accent', dot: 'bg-accent' },
	Expired: { label: 'Expired', badge: 'border-line-2 bg-surface-2 text-muted', dot: 'bg-muted' },
	Revoked: { label: 'Revoked', badge: 'border-danger/30 bg-danger/10 text-danger', dot: 'bg-danger' }
};

/** Active passcodes first (those are the ones that matter), then the rest, each group newest first. */
export function sortPasscodes(passcodes: Passcode[]): Passcode[] {
	const rank = (p: Passcode) => (p.status === 'Active' ? 0 : 1);
	return [...passcodes].sort(
		(a, b) => rank(a) - rank(b) || new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()
	);
}

/** Whether the label can be used: something other than spaces, and not longer than the API allows. */
export function labelError(label: string): string | null {
	const trimmed = label.trim();
	if (trimmed.length === 0) return 'Say who this passcode is for.';
	if (trimmed.length > MAX_LABEL_LENGTH) return `Keep it under ${MAX_LABEL_LENGTH} characters.`;
	return null;
}

/**
 * A message ready to paste to the person the passcode is for. The code appears exactly once in it,
 * and the address is built from where this site is served.
 */
export function shareMessage(code: string, origin: string, expiresAt: string, timeZone?: string): string {
	return [
		'You have been given friend access to my repository health monitor.',
		'',
		`1. Open ${origin}/friends/login`,
		`2. Enter this passcode: ${code}`,
		'',
		`It works until ${formatDateTime(expiresAt, timeZone)}.`
	].join('\n');
}
