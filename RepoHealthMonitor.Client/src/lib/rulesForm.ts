import type { CheckInfo, RuleSet, Severity } from '#lib/api/types.ts';

/** One row of the rules form: a check with the values the form shows, defaults filled in. */
export interface CheckRow {
	key: string;
	name: string;
	enabled: boolean;
	maxScore: number;
	severity: Severity;
	defaultMaxScore: number;
	defaultSeverity: Severity;
}

/** What the form edits. Numbers are null while an input is empty or not a number. */
export interface RuleDraft {
	minReadmeLength: number | null;
	inactiveAfterDays: number | null;
	requiredReadmeSections: string[];
	checks: CheckRow[];
}

export const LIMITS = {
	minReadmeLength: { min: 0, max: 20000 },
	inactiveAfterDays: { min: 1, max: 3650 },
	maxScore: { min: 1, max: 100 }
} as const;

export const SEVERITIES: Severity[] = ['Critical', 'Warning', 'Info'];

/** The form's starting point: the stored rules with each check's own defaults filled in for anything not overridden. */
export function toDraft(rules: RuleSet, checks: CheckInfo[]): RuleDraft {
	return {
		minReadmeLength: rules.minReadmeLength,
		inactiveAfterDays: rules.inactiveAfterDays,
		requiredReadmeSections: [...rules.requiredReadmeSections],
		checks: checks.map((check) => {
			const stored = rules.checks[check.key];
			return {
				key: check.key,
				name: check.name,
				enabled: stored?.enabled ?? true,
				maxScore: stored?.maxScore ?? check.defaultMaxScore,
				severity: stored?.severity ?? check.defaultSeverity,
				defaultMaxScore: check.defaultMaxScore,
				defaultSeverity: check.defaultSeverity
			};
		})
	};
}

/**
 * The rules to send. Only checks that differ from their defaults are listed, so "default" is one state and
 * the stored rules say what was actually changed. Throws if the draft is not valid: check with
 * {@link validateDraft} first.
 */
export function toRuleSet(draft: RuleDraft): RuleSet {
	if (draft.minReadmeLength === null || draft.inactiveAfterDays === null) {
		throw new Error('The draft has an empty number; validate it before saving.');
	}

	const checks: RuleSet['checks'] = {};
	for (const row of draft.checks) {
		const weightChanged = row.maxScore !== row.defaultMaxScore;
		const severityChanged = row.severity !== row.defaultSeverity;
		if (row.enabled && !weightChanged && !severityChanged) continue;

		checks[row.key] = {
			enabled: row.enabled,
			maxScore: weightChanged ? row.maxScore : null,
			severity: severityChanged ? row.severity : null
		};
	}

	return {
		minReadmeLength: draft.minReadmeLength,
		inactiveAfterDays: draft.inactiveAfterDays,
		requiredReadmeSections: [...draft.requiredReadmeSections],
		checks
	};
}

export interface DraftErrors {
	minReadmeLength?: string;
	inactiveAfterDays?: string;
	checks?: string;
	/** Problems with one check's weight, by check key. */
	weights: Record<string, string>;
}

const isWholeNumberIn = (value: number | null, min: number, max: number) =>
	value !== null && Number.isInteger(value) && value >= min && value <= max;

/** The same limits the API enforces, so the form can say what is wrong before anything is sent. Empty means valid. */
export function validateDraft(draft: RuleDraft): DraftErrors {
	const errors: DraftErrors = { weights: {} };

	const length = LIMITS.minReadmeLength;
	if (!isWholeNumberIn(draft.minReadmeLength, length.min, length.max)) {
		errors.minReadmeLength = `A whole number from ${length.min} to ${length.max}.`;
	}

	const days = LIMITS.inactiveAfterDays;
	if (!isWholeNumberIn(draft.inactiveAfterDays, days.min, days.max)) {
		errors.inactiveAfterDays = `A whole number of days from ${days.min} to ${days.max}.`;
	}

	const weight = LIMITS.maxScore;
	for (const row of draft.checks) {
		if (row.enabled && !isWholeNumberIn(row.maxScore, weight.min, weight.max)) {
			errors.weights[row.key] = `${weight.min} to ${weight.max}`;
		}
	}

	if (draft.checks.length > 0 && !draft.checks.some((row) => row.enabled)) {
		errors.checks = 'At least one check must stay enabled, or there would be nothing to score.';
	}

	return errors;
}

export function hasErrors(errors: DraftErrors): boolean {
	return (
		errors.minReadmeLength !== undefined ||
		errors.inactiveAfterDays !== undefined ||
		errors.checks !== undefined ||
		Object.keys(errors.weights).length > 0
	);
}

/** Whether the draft would save something different from the rules it started from. */
export function isDirty(draft: RuleDraft, original: RuleDraft): boolean {
	return JSON.stringify(normalize(draft)) !== JSON.stringify(normalize(original));
}

function normalize(draft: RuleDraft) {
	return {
		...draft,
		// The order the sections were ticked in makes no difference.
		requiredReadmeSections: [...draft.requiredReadmeSections].sort()
	};
}

/**
 * How much of the total score each enabled check is worth, as whole percentages. A disabled check is worth 0.
 * Scores are normalized to 100, so only the ratio between weights matters, and this makes that visible.
 */
export function weightShares(rows: CheckRow[]): Record<string, number> {
	const total = rows.filter((r) => r.enabled).reduce((sum, r) => sum + (Number.isFinite(r.maxScore) ? r.maxScore : 0), 0);

	return Object.fromEntries(
		rows.map((r) => [r.key, r.enabled && total > 0 ? Math.round((r.maxScore / total) * 100) : 0])
	);
}

/** Sections shown as words, not keys. */
export const SECTION_LABELS: Record<string, string> = {
	description: 'Description',
	installation: 'Installation',
	usage: 'Usage',
	license: 'License'
};

export const sectionLabel = (key: string) => SECTION_LABELS[key] ?? key;
