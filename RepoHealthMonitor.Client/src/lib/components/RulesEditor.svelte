<script lang="ts">
	import type { CheckInfo, RuleSet } from '#lib/api/types.ts';
	import { hasErrors, isDirty, toDraft, toRuleSet, validateDraft, type RuleDraft } from '#lib/rulesForm.ts';
	import RulesForm from './RulesForm.svelte';

	interface Props {
		/** The rules as they are saved right now. The editor starts from these and never watches them again. */
		source: RuleSet;
		checks: CheckInfo[];
		sections: string[];
		/** Editing the default rules, rather than one repository's own. */
		isGlobal: boolean;
		/** This repository has rules of its own (only meaningful when not editing the default rules). */
		isCustom: boolean;
		busy: boolean;
		onsave: (rules: RuleSet) => void;
		onreset: () => void;
	}

	let { source, checks, sections, isGlobal, isCustom, busy, onsave, onreset }: Props = $props();

	// Deliberately read once: the draft is a private copy that the visitor edits. The page creates a fresh
	// editor (with a {#key} block) when the scope changes or a save lands, so it never needs to sync back.
	// svelte-ignore state_referenced_locally
	const initial = toDraft(source, checks);
	// svelte-ignore state_referenced_locally
	let draft = $state<RuleDraft>(toDraft(source, checks));

	const errors = $derived(validateDraft(draft));
	const dirty = $derived(isDirty(draft, initial));
	// An edit to a repository that follows the default rules would give it a set of its own, so say so.
	const createsOverride = $derived(!isGlobal && !isCustom);

	function save() {
		if (!dirty || hasErrors(errors) || busy) return;
		onsave(toRuleSet(draft));
	}

	function discard() {
		draft = toDraft(source, checks);
	}
</script>

<div class="rounded-xl border border-line bg-surface p-6">
	<RulesForm bind:draft {sections} {errors} disabled={busy} />
</div>

<div class="sticky bottom-0 -mx-4 mt-4 flex flex-wrap items-center gap-3 border-t border-line bg-bg/95 px-4 py-4 backdrop-blur sm:-mx-8 sm:px-8">
	<button type="button" onclick={save} disabled={!dirty || hasErrors(errors) || busy} class="cursor-pointer rounded-lg bg-accent px-5 py-2.5 text-sm font-bold text-black transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-40">
		{busy ? 'Saving…' : createsOverride ? 'Save as its own rules' : 'Save rules'}
	</button>
	<button type="button" onclick={discard} disabled={!dirty || busy} class="cursor-pointer rounded-lg border border-line-2 bg-surface px-4 py-2.5 text-sm font-medium transition-colors hover:border-muted disabled:cursor-not-allowed disabled:opacity-40">
		Discard changes
	</button>
	{#if isCustom}
		<button type="button" onclick={onreset} disabled={busy} class="ml-auto cursor-pointer rounded-lg border border-danger/40 px-4 py-2.5 text-sm font-medium text-danger transition-colors hover:bg-danger/10 disabled:cursor-not-allowed disabled:opacity-40">
			Use the default rules
		</button>
	{/if}
	{#if dirty}<span class="text-xs text-muted">Unsaved changes</span>{/if}
</div>
