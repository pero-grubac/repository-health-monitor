<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { page } from '$app/state';
	import { getAdminRepos, getChecks, getRepoRules, getRules, resetRepoRules, saveRepoRules, saveRules } from '#lib/api/admin.ts';
	import type { RuleSet } from '#lib/api/types.ts';
	import { asSentence } from '#lib/format.ts';
	import { queryClient } from '#lib/query.ts';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import RulesEditor from '#lib/components/RulesEditor.svelte';
	import RunScanControl from '#lib/components/RunScanControl.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';

	/** 'global' edits the rules every repository follows; a number edits that repository's own rules. */
	const startRepo = Number(page.url.searchParams.get('repo'));
	let scope = $state<'global' | number>(Number.isInteger(startRepo) && startRepo > 0 ? startRepo : 'global');
	/** Bumped after a save or reset lands, so the editor starts again from what the server now holds. */
	let version = $state(0);

	const rules = createQuery(() => ({ queryKey: ['admin', 'rules'], queryFn: ({ signal }) => getRules(signal), staleTime: 30_000 }));
	const checks = createQuery(() => ({ queryKey: ['admin', 'checks'], queryFn: ({ signal }) => getChecks(signal), staleTime: 5 * 60_000 }));
	const repos = createQuery(() => ({ queryKey: ['admin', 'repos'], queryFn: ({ signal }) => getAdminRepos(signal), staleTime: 30_000 }));
	const repoRules = createQuery(() => ({
		queryKey: ['admin', 'rules', 'repo', scope],
		queryFn: ({ signal }) => getRepoRules(scope as number, signal),
		enabled: typeof scope === 'number',
		// A repository's own rules must always be read fresh: it is what the editor starts from.
		staleTime: 0,
		gcTime: 0
	}));

	const isGlobal = $derived(scope === 'global');

	// Every query's state is read here, without short-circuiting. The query library only re-renders for the
	// properties that were actually read, so `a.isPending || b.isPending` would never notice `b` finishing.
	const failed = $derived([rules.isError, checks.isError, repoRules.isError].some(Boolean));
	const loading = $derived([rules.isPending, checks.isPending, !isGlobal && repoRules.isPending].some(Boolean));
	const scopeName = $derived(
		isGlobal ? 'all repositories' : (repos.data?.repos.find((r) => r.id === scope)?.name ?? 'this repository')
	);
	const ownRuleIds = $derived(new Set(rules.data?.overrides.map((o) => o.repositoryId) ?? []));
	const sortedRepos = $derived(
		[...(repos.data?.repos ?? [])].sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' }))
	);

	let busy = $state(false);
	let notice = $state<{ kind: 'ok' | 'error'; text: string } | null>(null);

	/** Runs a save or reset, reports how it went, and restarts the editor from the server's answer. */
	async function apply(action: () => Promise<unknown>, success: string) {
		if (busy) return;

		busy = true;
		notice = null;
		try {
			await action();
			await queryClient.invalidateQueries({ queryKey: ['admin', 'rules'] });
			notice = { kind: 'ok', text: success };
			version += 1;
		} catch (error) {
			notice = { kind: 'error', text: asSentence(error instanceof Error ? error.message : 'Something went wrong') };
		} finally {
			busy = false;
		}
	}

	const save = (ruleSet: RuleSet) =>
		apply(
			() => (typeof scope === 'number' ? saveRepoRules(scope, ruleSet) : saveRules(ruleSet)),
			`Saved rules for ${scopeName}. They apply from the next scan.`
		);

	const reset = () =>
		typeof scope === 'number'
			? apply(() => resetRepoRules(scope as number), `${scopeName} follows the default rules again. This applies from the next scan.`)
			: undefined;

	function pickScope(value: string) {
		notice = null;
		scope = value === 'global' ? 'global' : Number(value);
	}

	function retry() {
		rules.refetch();
		checks.refetch();
		if (typeof scope === 'number') repoRules.refetch();
	}
</script>

<svelte:head><title>Rules · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-3xl px-4 py-8 sm:px-8">
	<header class="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
		<div class="min-w-0">
			<h1 class="font-mono text-2xl font-bold">Rules</h1>
			<p class="mt-1 text-sm text-muted">What a scan checks and how it scores. Changes apply from the next scan; past results stay as they were.</p>
		</div>
		<RunScanControl />
	</header>

	<div class="mt-6 rounded-xl border border-line bg-surface p-5">
		<label for="scope" class="block text-sm font-medium">Editing rules for</label>
		<select id="scope" value={isGlobal ? 'global' : String(scope)} onchange={(e) => pickScope(e.currentTarget.value)} class="mt-2 w-full cursor-pointer rounded-lg border border-line-2 bg-bg px-3 py-2 text-sm focus:border-accent focus:outline-none" disabled={busy}>
			<option value="global">All repositories (the default rules)</option>
			<optgroup label="One repository">
				{#each sortedRepos as repo (repo.id)}
					<option value={String(repo.id)}>{repo.name}{ownRuleIds.has(repo.id) ? ' · own rules' : ''}</option>
				{/each}
			</optgroup>
		</select>

		{#if isGlobal}
			<p class="mt-3 text-xs text-muted">
				These rules apply to every repository that does not have its own.
				{#if (rules.data?.overrides.length ?? 0) > 0}
					{rules.data?.overrides.length} {rules.data?.overrides.length === 1 ? 'repository has' : 'repositories have'} their own:
					{#each rules.data?.overrides ?? [] as own, i (own.repositoryId)}
						<button type="button" onclick={() => pickScope(String(own.repositoryId))} class="cursor-pointer font-mono text-fg underline-offset-2 hover:text-accent hover:underline">{own.repositoryName}</button>{i < (rules.data?.overrides.length ?? 0) - 1 ? ', ' : '.'}
					{/each}
				{/if}
			</p>
		{:else if repoRules.data?.isCustom}
			<p class="mt-3 text-xs text-accent">This repository has its own rules. The default rules no longer apply to it at all.</p>
		{:else if repoRules.data}
			<p class="mt-3 text-xs text-muted">This repository follows the default rules. Saving a change here gives it a set of its own.</p>
		{/if}
	</div>

	<div class="mt-4 min-h-6 text-sm" aria-live="polite">
		{#if notice}
			<p class={notice.kind === 'ok' ? 'text-accent' : 'text-danger'} role={notice.kind === 'error' ? 'alert' : undefined}>{notice.text}</p>
		{/if}
	</div>

	<div class="mt-2">
		{#if failed}
			<ErrorState title="Could not load the rules" message={(rules.error ?? checks.error ?? repoRules.error)?.message ?? 'Something went wrong.'} onretry={retry} />
		{:else if loading}
			<div class="space-y-4"><Skeleton class="h-28 rounded-xl" /><Skeleton class="h-24 rounded-xl" /><Skeleton class="h-72 rounded-xl" /></div>
		{:else if rules.data && checks.data}
			{#key `${String(scope)}:${version}`}
				<RulesEditor
					source={isGlobal ? rules.data.rules : (repoRules.data?.rules ?? rules.data.rules)}
					checks={checks.data}
					sections={rules.data.availableSections}
					{isGlobal}
					isCustom={repoRules.data?.isCustom ?? false}
					{busy}
					onsave={save}
					onreset={reset}
				/>
			{/key}
		{/if}
	</div>
</main>
