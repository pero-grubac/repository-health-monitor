import type { HealthStatus, ScanStatus, Severity } from '#lib/api/types.ts';

interface StatusMeta {
	label: string;
	/** Raw colour, for SVG strokes. */
	color: string;
	/** Complete class strings, so Tailwind can see them. */
	text: string;
	badge: string;
	dot: string;
}

/**
 * Colour is never the only signal: every status also has a text label.
 * The 70 / 50 thresholds live on the server; the API sends the status ready-made.
 */
export const STATUS_META: Record<HealthStatus, StatusMeta> = {
	Passing: {
		label: 'Passing',
		color: 'var(--color-accent)',
		text: 'text-accent',
		badge: 'border-accent/30 bg-accent/10 text-accent',
		dot: 'bg-accent'
	},
	Warning: {
		label: 'Warning',
		color: 'var(--color-warn)',
		text: 'text-warn',
		badge: 'border-warn/30 bg-warn/10 text-warn',
		dot: 'bg-warn'
	},
	Critical: {
		label: 'Critical',
		color: 'var(--color-danger)',
		text: 'text-danger',
		badge: 'border-danger/30 bg-danger/10 text-danger',
		dot: 'bg-danger'
	}
};

export const NEUTRAL_COLOR = 'var(--color-line-2)';

/** How an issue or failed check is labelled. Again text and colour together. */
export const SEVERITY_META: Record<Severity, { label: string; badge: string; dot: string }> = {
	Critical: { label: 'Critical', badge: 'border-danger/30 bg-danger/10 text-danger', dot: 'bg-danger' },
	Warning: { label: 'Warning', badge: 'border-warn/30 bg-warn/10 text-warn', dot: 'bg-warn' },
	Info: { label: 'Info', badge: 'border-line-2 bg-surface-2 text-muted', dot: 'bg-muted' }
};

/** How a scan run is labelled. */
export const SCAN_STATUS_META: Record<ScanStatus, { label: string; badge: string; dot: string }> = {
	Completed: { label: 'Completed', badge: 'border-accent/30 bg-accent/10 text-accent', dot: 'bg-accent' },
	Running: { label: 'Running', badge: 'border-warn/30 bg-warn/10 text-warn', dot: 'bg-warn animate-pulse' },
	Failed: { label: 'Failed', badge: 'border-danger/30 bg-danger/10 text-danger', dot: 'bg-danger' }
};
