<script lang="ts">
	import { SEVERITIES, sectionLabel, weightShares, type DraftErrors, type RuleDraft } from '#lib/rulesForm.ts';
	import Toggle from './Toggle.svelte';

	interface Props {
		draft: RuleDraft;
		/** The README sections that can be required, from the API. */
		sections: string[];
		errors: DraftErrors;
		disabled?: boolean;
	}

	let { draft = $bindable(), sections, errors, disabled = false }: Props = $props();

	const shares = $derived(weightShares(draft.checks));

	function toggleSection(key: string) {
		draft.requiredReadmeSections = draft.requiredReadmeSections.includes(key)
			? draft.requiredReadmeSections.filter((s) => s !== key)
			: [...draft.requiredReadmeSections, key];
	}

	const input =
		'w-28 rounded-lg border bg-bg px-3 py-2 font-mono text-sm focus:outline-none disabled:opacity-60';
	const ok = 'border-line-2 focus:border-accent';
	const bad = 'border-danger focus:border-danger';
</script>

<div class="space-y-8">
	<section aria-labelledby="readme-heading">
		<h2 id="readme-heading" class="font-mono text-sm font-bold">README</h2>

		<div class="mt-4">
			<label for="min-length" class="block text-sm font-medium">Minimum length</label>
			<p class="mt-0.5 text-xs text-muted">Characters. A shorter README counts as too short. 0 turns this off.</p>
			<div class="mt-2 flex items-center gap-2">
				<input id="min-length" type="number" min="0" max="20000" step="1" bind:value={draft.minReadmeLength} {disabled} aria-invalid={errors.minReadmeLength ? 'true' : undefined} aria-describedby={errors.minReadmeLength ? 'min-length-error' : undefined} class="{input} {errors.minReadmeLength ? bad : ok}" />
				<span class="text-sm text-muted">characters</span>
			</div>
			{#if errors.minReadmeLength}<p id="min-length-error" class="mt-1 text-xs text-danger" role="alert">{errors.minReadmeLength}</p>{/if}
		</div>

		<fieldset class="mt-6">
			<legend class="text-sm font-medium">Required sections</legend>
			<p class="mt-0.5 text-xs text-muted">A README needs a heading for each ticked section. Most READMEs have no License section, since GitHub shows the LICENSE file.</p>
			<div class="mt-3 flex flex-wrap gap-2">
				{#each sections as key (key)}
					{@const on = draft.requiredReadmeSections.includes(key)}
					<label class="inline-flex cursor-pointer items-center gap-2 rounded-lg border px-3 py-2 text-sm transition-colors {on ? 'border-accent/40 bg-accent/10 text-accent' : 'border-line-2 text-muted hover:border-muted'} {disabled ? 'cursor-not-allowed opacity-60' : ''}">
						<input type="checkbox" checked={on} onchange={() => toggleSection(key)} {disabled} class="size-4 cursor-pointer accent-[var(--color-accent)]" />
						{sectionLabel(key)}
					</label>
				{/each}
			</div>
		</fieldset>
	</section>

	<section aria-labelledby="activity-heading">
		<h2 id="activity-heading" class="font-mono text-sm font-bold">Activity</h2>
		<div class="mt-4">
			<label for="inactive-days" class="block text-sm font-medium">Inactive after</label>
			<p class="mt-0.5 text-xs text-muted">A repository with no commit for this long loses points. Twice as long counts as abandoned.</p>
			<div class="mt-2 flex items-center gap-2">
				<input id="inactive-days" type="number" min="1" max="3650" step="1" bind:value={draft.inactiveAfterDays} {disabled} aria-invalid={errors.inactiveAfterDays ? 'true' : undefined} aria-describedby={errors.inactiveAfterDays ? 'inactive-days-error' : undefined} class="{input} {errors.inactiveAfterDays ? bad : ok}" />
				<span class="text-sm text-muted">days</span>
			</div>
			{#if errors.inactiveAfterDays}<p id="inactive-days-error" class="mt-1 text-xs text-danger" role="alert">{errors.inactiveAfterDays}</p>{/if}
		</div>
	</section>

	<section aria-labelledby="checks-heading">
		<h2 id="checks-heading" class="font-mono text-sm font-bold">Checks</h2>
		<p class="mt-1 text-xs text-muted">
			Switch a check off, change how much it is worth, or how serious a failure is. The score is always out of 100,
			so only the proportions between weights matter.
		</p>

		<div class="mt-4 overflow-hidden rounded-xl border border-line">
			<div class="hidden grid-cols-[52px_minmax(0,1fr)_110px_120px_56px] items-center gap-4 border-b border-line bg-surface px-4 py-2 text-xs font-medium tracking-wider text-muted uppercase sm:grid">
				<span>On</span><span>Check</span><span>Weight</span><span>Severity</span><span class="text-right">Share</span>
			</div>
			<ul class="divide-y divide-line bg-surface">
				{#each draft.checks as row (row.key)}
					{@const weightError = errors.weights[row.key]}
					<li class="grid grid-cols-[52px_minmax(0,1fr)_auto] items-center gap-x-4 gap-y-3 px-4 py-3 sm:grid-cols-[52px_minmax(0,1fr)_110px_120px_56px] {row.enabled ? '' : 'opacity-70'}">
						<Toggle checked={row.enabled} label="{row.name} check" {disabled} onchange={(on) => (row.enabled = on)} />
						<span class="min-w-0">
							<span class="block font-mono text-sm font-bold">{row.name}</span>
							{#if row.maxScore !== row.defaultMaxScore || row.severity !== row.defaultSeverity}
								<span class="block text-xs text-muted">default {row.defaultMaxScore} · {row.defaultSeverity}</span>
							{/if}
						</span>
						<span class="text-right font-mono text-sm text-muted sm:order-last">{shares[row.key]}%</span>

						<span class="col-span-3 col-start-1 flex flex-wrap items-center gap-3 sm:contents">
							<span class="flex flex-col">
								<label for="w-{row.key}" class="sr-only">{row.name} weight</label>
								<input id="w-{row.key}" type="number" min="1" max="100" step="1" bind:value={row.maxScore} disabled={disabled || !row.enabled} aria-invalid={weightError ? 'true' : undefined} class="w-24 rounded-lg border bg-bg px-3 py-1.5 font-mono text-sm focus:outline-none disabled:opacity-50 {weightError ? bad : ok}" />
								{#if weightError}<span class="mt-0.5 text-[11px] text-danger" role="alert">{weightError}</span>{/if}
							</span>
							<span>
								<label for="s-{row.key}" class="sr-only">{row.name} severity</label>
								<select id="s-{row.key}" bind:value={row.severity} disabled={disabled || !row.enabled} class="cursor-pointer rounded-lg border border-line-2 bg-bg px-3 py-1.5 text-sm focus:border-accent focus:outline-none disabled:opacity-50">
									{#each SEVERITIES as severity (severity)}<option value={severity}>{severity}</option>{/each}
								</select>
							</span>
						</span>
					</li>
				{/each}
			</ul>
		</div>
		{#if errors.checks}<p class="mt-2 text-sm text-danger" role="alert">{errors.checks}</p>{/if}
	</section>
</div>
