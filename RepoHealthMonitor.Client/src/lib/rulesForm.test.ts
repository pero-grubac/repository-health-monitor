import { describe, expect, it } from 'vitest';
import type { CheckInfo, RuleSet } from '#lib/api/types.ts';
import { hasErrors, isDirty, toDraft, toRuleSet, validateDraft, weightShares, type RuleDraft } from './rulesForm';

const checks: CheckInfo[] = [
	{ key: 'readme', name: 'README', defaultMaxScore: 25, defaultSeverity: 'Critical' },
	{ key: 'tests', name: 'Tests', defaultMaxScore: 20, defaultSeverity: 'Warning' },
	{ key: 'cicd', name: 'CI/CD', defaultMaxScore: 15, defaultSeverity: 'Warning' }
];

const rules = (extra: Partial<RuleSet> = {}): RuleSet => ({
	minReadmeLength: 200,
	inactiveAfterDays: 180,
	requiredReadmeSections: ['description', 'installation', 'usage'],
	checks: {},
	...extra
});

const draft = (extra: Partial<RuleDraft> = {}): RuleDraft => ({ ...toDraft(rules(), checks), ...extra });

describe('toDraft', () => {
	it('fills every check with its own defaults when nothing is overridden', () => {
		const rows = toDraft(rules(), checks).checks;

		expect(rows.map((r) => [r.key, r.enabled, r.maxScore, r.severity])).toEqual([
			['readme', true, 25, 'Critical'],
			['tests', true, 20, 'Warning'],
			['cicd', true, 15, 'Warning']
		]);
	});

	it('applies stored overrides, leaving the rest at their defaults', () => {
		const rows = toDraft(
			rules({ checks: { tests: { enabled: false, maxScore: null, severity: null }, cicd: { enabled: true, maxScore: 40, severity: 'Critical' } } }),
			checks
		).checks;

		expect(rows[0]).toMatchObject({ enabled: true, maxScore: 25 });
		expect(rows[1]).toMatchObject({ enabled: false, maxScore: 20, severity: 'Warning' });
		expect(rows[2]).toMatchObject({ enabled: true, maxScore: 40, severity: 'Critical' });
	});

	it('keeps the defaults on each row so the form can show what a value is compared with', () => {
		const row = toDraft(rules({ checks: { cicd: { enabled: true, maxScore: 40, severity: null } } }), checks).checks[2];

		expect(row.defaultMaxScore).toBe(15);
		expect(row.defaultSeverity).toBe('Warning');
	});

	it('copies the sections, so editing the draft never edits the stored rules', () => {
		const stored = rules();
		const d = toDraft(stored, checks);

		d.requiredReadmeSections.push('license');

		expect(stored.requiredReadmeSections).toEqual(['description', 'installation', 'usage']);
	});

	it('shows a check the server does not know about nowhere (only listed checks get rows)', () => {
		const d = toDraft(rules({ checks: { ghost: { enabled: false, maxScore: null, severity: null } } }), checks);

		expect(d.checks.map((r) => r.key)).toEqual(['readme', 'tests', 'cicd']);
	});
});

describe('toRuleSet', () => {
	it('lists nothing for checks that are exactly at their defaults', () => {
		expect(toRuleSet(draft()).checks).toEqual({});
	});

	it('lists a disabled check, and only the fields that differ for the others', () => {
		const d = draft();
		d.checks[1].enabled = false;
		d.checks[2].maxScore = 30;
		d.checks[0].severity = 'Info';

		expect(toRuleSet(d).checks).toEqual({
			tests: { enabled: false, maxScore: null, severity: null },
			cicd: { enabled: true, maxScore: 30, severity: null },
			readme: { enabled: true, maxScore: null, severity: 'Info' }
		});
	});

	it('round-trips: turning saved rules into a draft and back gives the same rules', () => {
		const saved = rules({
			minReadmeLength: 500,
			requiredReadmeSections: ['usage'],
			checks: { tests: { enabled: false, maxScore: null, severity: null }, cicd: { enabled: true, maxScore: 40, severity: null } }
		});

		expect(toRuleSet(toDraft(saved, checks))).toEqual(saved);
	});

	it('refuses to build rules from a draft with an empty number', () => {
		expect(() => toRuleSet(draft({ minReadmeLength: null }))).toThrow();
		expect(() => toRuleSet(draft({ inactiveAfterDays: null }))).toThrow();
	});
});

describe('validateDraft', () => {
	it('accepts the defaults', () => {
		expect(hasErrors(validateDraft(draft()))).toBe(false);
	});

	it('accepts the edges of every range', () => {
		expect(hasErrors(validateDraft(draft({ minReadmeLength: 0, inactiveAfterDays: 1 })))).toBe(false);
		expect(hasErrors(validateDraft(draft({ minReadmeLength: 20000, inactiveAfterDays: 3650 })))).toBe(false);
	});

	it.each([
		['minReadmeLength', { minReadmeLength: -1 }],
		['minReadmeLength', { minReadmeLength: 20001 }],
		['minReadmeLength', { minReadmeLength: 1.5 }],
		['minReadmeLength', { minReadmeLength: null }],
		['inactiveAfterDays', { inactiveAfterDays: 0 }],
		['inactiveAfterDays', { inactiveAfterDays: 3651 }],
		['inactiveAfterDays', { inactiveAfterDays: null }]
	] as const)('flags %s for %j', (field, change) => {
		expect(validateDraft(draft(change))[field]).toBeTruthy();
	});

	it('flags a weight outside 1 to 100, but only on checks that are switched on', () => {
		const d = draft();
		d.checks[0].maxScore = 0;
		d.checks[1].maxScore = 101;
		d.checks[2].maxScore = 0;
		d.checks[2].enabled = false;

		expect(Object.keys(validateDraft(d).weights)).toEqual(['readme', 'tests']);
	});

	it('flags a draft with every check switched off', () => {
		const d = draft();
		d.checks.forEach((r) => (r.enabled = false));

		expect(validateDraft(d).checks).toContain('At least one check');
	});

	it('is fine with one check left on', () => {
		const d = draft();
		d.checks[0].enabled = false;
		d.checks[1].enabled = false;

		expect(validateDraft(d).checks).toBeUndefined();
	});
});

describe('isDirty', () => {
	it('is false for an untouched draft', () => {
		expect(isDirty(draft(), draft())).toBe(false);
	});

	it('is true after any real change', () => {
		const changes: ((d: RuleDraft) => void)[] = [
			(d) => (d.minReadmeLength = 300),
			(d) => (d.inactiveAfterDays = 90),
			(d) => d.requiredReadmeSections.push('license'),
			(d) => (d.checks[0].enabled = false),
			(d) => (d.checks[1].maxScore = 30),
			(d) => (d.checks[2].severity = 'Critical')
		];

		for (const change of changes) {
			const d = draft();
			change(d);
			expect(isDirty(d, draft())).toBe(true);
		}
	});

	it('ignores the order the sections were ticked in', () => {
		const a = draft({ requiredReadmeSections: ['usage', 'description'] });
		const b = draft({ requiredReadmeSections: ['description', 'usage'] });

		expect(isDirty(a, b)).toBe(false);
	});

	it('is false again after a change is undone', () => {
		const d = draft();
		d.checks[0].maxScore = 30;
		d.checks[0].maxScore = 25;

		expect(isDirty(d, draft())).toBe(false);
	});
});

describe('weightShares', () => {
	it('shows each enabled check as its share of the total', () => {
		const shares = weightShares(toDraft(rules(), checks).checks);

		expect(shares).toEqual({ readme: 42, tests: 33, cicd: 25 }); // 25, 20, 15 of 60
	});

	it('gives a disabled check no share, and re-divides among the rest', () => {
		const rows = toDraft(rules(), checks).checks;
		rows[0].enabled = false;

		expect(weightShares(rows)).toEqual({ readme: 0, tests: 57, cicd: 43 }); // 20, 15 of 35
	});

	it('does not divide by zero when nothing is enabled', () => {
		const rows = toDraft(rules(), checks).checks;
		rows.forEach((r) => (r.enabled = false));

		expect(weightShares(rows)).toEqual({ readme: 0, tests: 0, cicd: 0 });
	});

	it('copes with a weight that is temporarily not a number while typing', () => {
		const rows = toDraft(rules(), checks).checks;
		rows[0].maxScore = Number.NaN;

		const shares = weightShares(rows);

		expect(shares.readme).toBeNaN();
		expect(Number.isFinite(shares.tests)).toBe(true);
	});
});
