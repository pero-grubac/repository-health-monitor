<script lang="ts">
	import { createQuery, keepPreviousData } from '@tanstack/svelte-query';
	import { ChevronLeft, ChevronRight, Eye, EyeOff, ExternalLink, GitPullRequestDraft, LoaderCircle, Wrench } from 'lucide-svelte';
	import { createGitHubIssue, getAdminRepos, getChecks, getGitHubIssueDraft, getIssues, setIssueIgnored } from '#lib/api/admin.ts';
	import type { AdminIssue, IssueState, Severity } from '#lib/api/types.ts';
	import { asSentence, formatRelative, safeExternalUrl } from '#lib/format.ts';
	import {
		DEFAULT_FILTERS,
		MAX_ISSUE_BODY,
		MAX_ISSUE_TITLE,
		canCreateGitHubIssue,
		issueTextChanged,
		issueTextProblem,
		pageInfo,
		type IssueFilters,
		type IssueText
	} from '#lib/issues.ts';
	import { queryClient } from '#lib/query.ts';
	import { SEVERITY_META } from '#lib/status.ts';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import FixPanel from '#lib/components/FixPanel.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';
	import StatTile from '#lib/components/StatTile.svelte';

	let filters = $state<IssueFilters>({ ...DEFAULT_FILTERS });

	const issues = createQuery(() => ({
		queryKey: ['admin', 'issues', { ...filters }],
		queryFn: ({ signal }) => getIssues(filters, signal),
		staleTime: 30_000,
		// Keep showing the current rows while the next page or filter loads, instead of flashing empty.
		placeholderData: keepPreviousData
	}));

	// Options for the repository and check dropdowns. Both are cached and shared with other pages.
	const repos = createQuery(() => ({
		queryKey: ['admin', 'repos'],
		queryFn: ({ signal }) => getAdminRepos(signal),
		staleTime: 30_000
	}));
	const checks = createQuery(() => ({
		queryKey: ['admin', 'checks'],
		queryFn: ({ signal }) => getChecks(signal),
		staleTime: 5 * 60_000
	}));

	const canCreate = $derived(issues.data?.canCreateOnGitHub ?? false);

	/** The issue whose suggested fix is open. */
	let fixFor = $state<number | null>(null);

	function fixOpened(issue: AdminIssue, number: number) {
		notice = { kind: 'ok', text: `Opened draft pull request #${number} in ${issue.repositoryName}. Review it on GitHub and merge it yourself when you are happy.` };
		fixFor = null;
		queryClient.invalidateQueries({ queryKey: ['admin', 'issues'] });
	}

	/** The issue whose text is being looked at, what the server proposed, and what is in the boxes now. */
	interface Editor {
		id: number;
		loading: boolean;
		error: string | null;
		original: IssueText | null;
		text: IssueText;
	}
	let editor = $state<Editor | null>(null);
	let creating = $state<number[]>([]);
	/** `undo` is the issue that was just ignored, so the message can offer to take it back. */
	let notice = $state<{ kind: 'ok' | 'error'; text: string; undo?: AdminIssue } | null>(null);
	let ignoring = $state<number[]>([]);

	const problem = $derived(editor && editor.original ? issueTextProblem(editor.text) : null);
	const changed = $derived(editor && editor.original ? issueTextChanged(editor.text, editor.original) : false);

	/** Fetches the text the issue would be posted with and shows it. Nothing is sent to GitHub yet. */
	async function openEditor(issue: AdminIssue) {
		notice = null;
		editor = { id: issue.id, loading: true, error: null, original: null, text: { title: '', body: '' } };
		try {
			const draft = await getGitHubIssueDraft(issue.id);
			// Ignore the answer if another issue was opened, or this one closed, while it loaded.
			if (editor?.id === issue.id) editor = { id: issue.id, loading: false, error: null, original: draft, text: { ...draft } };
		} catch (error) {
			if (editor?.id === issue.id) {
				editor = { ...editor, loading: false, error: asSentence(error instanceof Error ? error.message : 'Could not prepare the issue') };
			}
		}
	}

	/** Posts exactly the text in the boxes. On a failure the panel stays open with the text as it was written. */
	async function createOnGitHub(issue: AdminIssue) {
		if (!editor || editor.id !== issue.id || problem || creating.includes(issue.id)) return;

		creating = [...creating, issue.id];
		notice = null;
		try {
			const created = await createGitHubIssue(issue.id, editor.text);
			notice = { kind: 'ok', text: `Created #${created.gitHubIssueNumber} on GitHub for ${issue.repositoryName}.` };
			editor = null;
			// The issue now says what is wrong: offer the fix for it straight away.
			if (issue.fixAvailable && issue.pullRequestNumber === null) fixFor = issue.id;
		} catch (error) {
			notice = { kind: 'error', text: asSentence(error instanceof Error ? error.message : 'Could not create the issue') };
		} finally {
			creating = creating.filter((id) => id !== issue.id);
			await queryClient.invalidateQueries({ queryKey: ['admin', 'issues'] });
		}
	}

	/** Hides an issue from the lists and counts, or brings it back. Nothing is deleted, and the score does not change. */
	async function setIgnored(issue: AdminIssue, ignored: boolean) {
		if (ignoring.includes(issue.id)) return;

		ignoring = [...ignoring, issue.id];
		notice = null;
		try {
			await setIssueIgnored(issue.id, ignored);
			// Whatever was open for this issue is no longer wanted.
			if (fixFor === issue.id) fixFor = null;
			if (editor?.id === issue.id) editor = null;
			notice = ignored
				? { kind: 'ok', text: 'Ignored. It is out of your lists and counts. You can find it under Ignored.', undo: issue }
				: { kind: 'ok', text: 'No longer ignored. It is back in the open list.' };
		} catch (error) {
			notice = { kind: 'error', text: asSentence(error instanceof Error ? error.message : 'Could not change that') };
		} finally {
			ignoring = ignoring.filter((id) => id !== issue.id);
			// Counts elsewhere (the dashboard, the repositories) change too.
			await queryClient.invalidateQueries({ queryKey: ['admin'] });
		}
	}

	const summary = $derived(issues.data?.summary);
	const items = $derived(issues.data?.items ?? []);
	const paging = $derived(issues.data ? pageInfo(issues.data.page, issues.data.pageSize, issues.data.total) : null);
	const repoOptions = $derived(
		[...(repos.data?.repos ?? [])].sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' }))
	);
	const filtered = $derived(
		filters.state !== DEFAULT_FILTERS.state || filters.repoId !== null || filters.severity !== null || filters.check !== null
	);

	/** Any change to a filter starts again from the first page. */
	function setFilter(change: Partial<IssueFilters>) {
		filters = { ...filters, ...change, page: 1 };
	}

	function goToPage(page: number) {
		filters = { ...filters, page };
		window.scrollTo({ top: 0 });
	}

	const states: { value: IssueState; label: string }[] = [
		{ value: 'open', label: 'Open' },
		{ value: 'closed', label: 'Fixed' },
		{ value: 'ignored', label: 'Ignored' },
		{ value: 'all', label: 'All' }
	];
	const severities: Severity[] = ['Critical', 'Warning', 'Info'];

	const tab = (active: boolean) =>
		`cursor-pointer px-4 py-1.5 text-sm font-medium transition-colors ${active ? 'bg-accent/10 text-accent' : 'text-muted hover:text-fg'}`;
	const chip = (active: boolean) =>
		`cursor-pointer rounded-full border px-3 py-1 text-xs font-medium transition-colors ${
			active ? 'border-accent bg-accent/10 text-accent' : 'border-line-2 text-muted hover:border-muted hover:text-fg'
		}`;
	const select =
		'cursor-pointer rounded-lg border border-line-2 bg-surface px-3 py-2 text-sm focus:border-accent focus:outline-none';
</script>

<svelte:head><title>Issues · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-6xl px-4 py-8 sm:px-8">
	<header>
		<h1 class="font-mono text-2xl font-bold">Issues</h1>
		<p class="mt-1 text-sm text-muted">Opened when a check fails, closed automatically when it passes again.</p>
		{#if issues.data && !canCreate}
			<p class="mt-2 text-xs text-muted">
				To create real GitHub issues from these, set <code class="font-mono text-fg/80">GitHub:IssuesToken</code> to a token with Issues read and write. See the README.
			</p>
		{/if}
	</header>

	<div class="mt-4 min-h-6 text-sm" aria-live="polite">
		{#if notice}
			<p class={notice.kind === 'ok' ? 'text-accent' : 'text-danger'} role={notice.kind === 'error' ? 'alert' : undefined}>
				{notice.text}
				{#if notice.undo}
					{@const undo = notice.undo}
					<button type="button" onclick={() => setIgnored(undo, false)} class="ml-2 cursor-pointer font-medium underline underline-offset-4 hover:opacity-80">Undo</button>
				{/if}
			</p>
		{/if}
	</div>

	<section class="mt-6" aria-label="Summary">
		{#if !summary}
			<div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
				{#each { length: 4 } as _, i (i)}<Skeleton class="h-[104px] rounded-xl" />{/each}
			</div>
		{:else}
			<dl class="grid grid-cols-2 gap-3 lg:grid-cols-4">
				<StatTile label="Open" value={summary.open} tone={summary.open > 0 ? 'text-warn' : 'text-fg'} />
				<StatTile label="Critical" value={summary.critical} tone={summary.critical > 0 ? 'text-danger' : 'text-fg'} />
				<StatTile label="Warnings" value={summary.warning} tone={summary.warning > 0 ? 'text-warn' : 'text-fg'} />
				<StatTile label="Fixed, last 30 days" value={summary.closedLast30Days} tone="text-accent" />
			</dl>
		{/if}
	</section>

	<div class="mt-8 space-y-4">
		<div class="flex flex-wrap items-center gap-x-6 gap-y-3">
			<div class="inline-flex overflow-hidden rounded-lg border border-line-2" role="group" aria-label="Show issues that are">
				{#each states as s (s.value)}
					<button type="button" aria-pressed={filters.state === s.value} onclick={() => setFilter({ state: s.value })} class={tab(filters.state === s.value)}>
						{s.label}{#if s.value === 'ignored' && summary && summary.ignored > 0}<span class="ml-1.5 font-mono text-xs opacity-70">{summary.ignored}</span>{/if}
					</button>
				{/each}
			</div>

			<div class="flex flex-wrap gap-2" role="group" aria-label="Filter by severity">
				<button type="button" aria-pressed={filters.severity === null} onclick={() => setFilter({ severity: null })} class={chip(filters.severity === null)}>Any severity</button>
				{#each severities as sev (sev)}
					<button type="button" aria-pressed={filters.severity === sev} onclick={() => setFilter({ severity: sev })} class={chip(filters.severity === sev)}>
						{SEVERITY_META[sev].label}
					</button>
				{/each}
			</div>
		</div>

		<div class="flex flex-wrap items-center gap-3">
			<label class="sr-only" for="repo-filter">Repository</label>
			<select id="repo-filter" class={select} value={filters.repoId ?? ''} onchange={(e) => setFilter({ repoId: e.currentTarget.value === '' ? null : Number(e.currentTarget.value) })}>
				<option value="">All repositories</option>
				{#each repoOptions as repo (repo.id)}<option value={repo.id}>{repo.name}</option>{/each}
			</select>

			<label class="sr-only" for="check-filter">Check</label>
			<select id="check-filter" class={select} value={filters.check ?? ''} onchange={(e) => setFilter({ check: e.currentTarget.value === '' ? null : e.currentTarget.value })}>
				<option value="">All checks</option>
				{#each checks.data ?? [] as check (check.key)}<option value={check.key}>{check.name}</option>{/each}
			</select>

			{#if filtered}
				<button type="button" onclick={() => (filters = { ...DEFAULT_FILTERS })} class="cursor-pointer text-sm text-muted underline-offset-4 transition-colors hover:text-fg hover:underline">
					Reset filters
				</button>
			{/if}
		</div>
	</div>

	{#if filters.state === 'ignored'}
		<p class="mt-4 max-w-2xl text-sm text-muted">
			Ignored issues are left out of every list and count, and a scan will not open them again. They still count in the repository's score.
			To stop scoring a check for one repository, switch it off under <a href="/admin/rules" class="text-accent underline-offset-4 hover:underline">Rules</a>.
		</p>
	{/if}

	<section class="mt-6" aria-label="Issue list" aria-busy={issues.isFetching}>
		{#if issues.isError}
			<ErrorState title="Could not load the issues" message={issues.error.message} onretry={() => issues.refetch()} />
		{:else if issues.isPending}
			<div class="space-y-3">{#each { length: 8 } as _, i (i)}<Skeleton class="h-16 rounded-xl" />{/each}</div>
		{:else if items.length === 0}
			<EmptyState
				title={filtered ? 'Nothing matches' : 'No open issues'}
				message={filtered
					? 'No issue matches these filters.'
					: 'Every check passes on every repository you scan. Ignored issues and those of repositories you do not scan are not counted.'}
			>
				{#if filtered}
					<button type="button" onclick={() => (filters = { ...DEFAULT_FILTERS })} class="mt-6 cursor-pointer rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted">
						Reset filters
					</button>
				{/if}
			</EmptyState>
		{:else}
			<ul class="divide-y divide-line overflow-hidden rounded-xl border border-line bg-surface {issues.isPlaceholderData ? 'opacity-60' : ''}">
				{#each items as issue (issue.id)}
					{@const sev = SEVERITY_META[issue.severity]}
					{@const githubUrl = issue.gitHubIssueUrl ? safeExternalUrl(issue.gitHubIssueUrl) : null}
					{@const pullUrl = issue.pullRequestUrl ? safeExternalUrl(issue.pullRequestUrl) : null}
					{@const canCreateIssue = canCreateGitHubIssue(issue, canCreate) && editor?.id !== issue.id}
					{@const canSuggest = issue.fixAvailable && issue.pullRequestNumber === null && fixFor !== issue.id}
					<li class="px-5 py-4">
						<div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:gap-4">
							<div class="flex min-w-0 flex-1 items-start gap-4">
								<span class="mt-0.5 inline-flex w-[76px] shrink-0 items-center justify-center rounded-full border px-2 py-0.5 font-mono text-[10px] font-bold tracking-wide uppercase {issue.closedAt ? 'border-line-2 text-muted' : sev.badge}">
									{sev.label}
								</span>
								<div class="min-w-0 flex-1">
									<p class="text-sm {issue.closedAt ? 'text-muted line-through decoration-line-2' : ''}">{issue.title}</p>
									<p class="mt-1 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted">
										<a href="/admin/repositories/{issue.repositoryId}" class="font-mono text-fg/80 transition-colors hover:text-accent">{issue.repositoryName}</a>
										{#if !issue.repositoryTracked}<span class="rounded-full border border-dashed border-line-2 px-2 py-0.5 text-[10px] font-medium tracking-wide uppercase" title="This repository is not scanned any more, so its issues are not counted">Not scanned</span>{/if}
										<span aria-hidden="true">·</span>
										<span>{issue.checkName}</span>
										<span aria-hidden="true">·</span>
										{#if issue.closedAt}
											<span class="text-accent">Fixed {formatRelative(issue.closedAt)}</span>
										{:else if issue.ignoredAt}
											<span>Ignored {formatRelative(issue.ignoredAt)}</span>
										{:else}
											<span>Opened {formatRelative(issue.openedAt)}</span>
										{/if}
									</p>
								</div>
							</div>

							{#if !issue.closedAt || issue.gitHubIssueNumber !== null || issue.pullRequestNumber !== null}
								<div class="flex flex-wrap items-center gap-2 pl-[92px] sm:justify-end sm:pl-0">
									{#if issue.ignoredAt}
										<button type="button" onclick={() => setIgnored(issue, false)} disabled={ignoring.includes(issue.id)} class="inline-flex cursor-pointer items-center gap-1.5 rounded-lg border border-line-2 bg-surface px-3 py-1.5 text-xs font-medium whitespace-nowrap transition-colors hover:border-accent hover:text-accent disabled:cursor-not-allowed disabled:opacity-50">
											<Eye class="size-3.5" aria-hidden="true" /> Stop ignoring
										</button>
									{:else}
									{#if issue.gitHubIssueNumber !== null}
										{#if githubUrl}
											<a href={githubUrl} target="_blank" rel="noopener noreferrer" class="inline-flex items-center gap-1.5 rounded-lg border border-line-2 bg-surface-2 px-3 py-1.5 text-xs font-medium whitespace-nowrap transition-colors hover:border-muted" aria-label="Open issue {issue.gitHubIssueNumber} on GitHub">
												<ExternalLink class="size-3.5" aria-hidden="true" /> GitHub #{issue.gitHubIssueNumber}
											</a>
										{:else}
											<span class="text-xs text-muted">GitHub #{issue.gitHubIssueNumber}</span>
										{/if}
									{:else if canCreateIssue}
										<button type="button" onclick={() => openEditor(issue)} class="cursor-pointer rounded-lg border border-line-2 bg-surface px-3 py-1.5 text-xs font-medium whitespace-nowrap transition-colors hover:border-accent hover:text-accent" aria-label="Create a GitHub issue for {issue.title} in {issue.repositoryName}">
											Create GitHub issue
										</button>
									{/if}

									{#if issue.pullRequestNumber !== null}
										{#if pullUrl}
											<a href={pullUrl} target="_blank" rel="noopener noreferrer" class="inline-flex items-center gap-1.5 rounded-lg border border-accent/40 bg-accent/10 px-3 py-1.5 text-xs font-medium whitespace-nowrap text-accent transition-colors hover:bg-accent/20" aria-label="Open draft pull request {issue.pullRequestNumber} on GitHub">
												<GitPullRequestDraft class="size-3.5" aria-hidden="true" /> Draft PR #{issue.pullRequestNumber}
											</a>
										{:else}
											<span class="text-xs text-muted">Draft PR #{issue.pullRequestNumber}</span>
										{/if}
									{:else if canSuggest}
										<button type="button" onclick={() => (fixFor = issue.id)} class="inline-flex cursor-pointer items-center gap-1.5 rounded-lg border border-line-2 bg-surface px-3 py-1.5 text-xs font-medium whitespace-nowrap transition-colors hover:border-accent hover:text-accent" aria-label="Show the suggested fix for {issue.title} in {issue.repositoryName}">
											<Wrench class="size-3.5" aria-hidden="true" /> Suggested fix
										</button>
									{/if}
									{#if !issue.closedAt}
										<button type="button" onclick={() => setIgnored(issue, true)} disabled={ignoring.includes(issue.id)} class="inline-flex cursor-pointer items-center gap-1.5 rounded-lg px-2 py-1.5 text-xs font-medium whitespace-nowrap text-muted transition-colors hover:text-fg disabled:cursor-not-allowed disabled:opacity-50" title="Hide this issue from your lists and counts. The score still includes it." aria-label="Ignore {issue.title} in {issue.repositoryName}">
											<EyeOff class="size-3.5" aria-hidden="true" /> Ignore
										</button>
									{/if}
									{/if}
								</div>
							{/if}
						</div>

						{#if editor?.id === issue.id}
							{@const busy = creating.includes(issue.id)}
							<div class="mt-4 rounded-xl border border-line-2 bg-bg p-4 sm:ml-[92px]" role="group" aria-label="New GitHub issue for {issue.repositoryName}">
								{#if editor.loading}
									<p class="flex items-center gap-2 text-sm text-muted"><LoaderCircle class="size-4 animate-spin" aria-hidden="true" /> Preparing the issue…</p>
								{:else if editor.error}
									<p class="text-sm text-danger" role="alert">{editor.error}</p>
									<button type="button" onclick={() => (editor = null)} class="mt-3 cursor-pointer text-sm text-muted transition-colors hover:text-fg">Close</button>
								{:else}
									<p class="text-xs text-muted">
										This is exactly what will be posted to <span class="font-mono text-fg/90">{issue.repositoryName}</span> on GitHub. Change it, or add to it, if you like.
										Anyone who can see that repository on GitHub will be able to read it.
									</p>

									<label for="gh-title-{issue.id}" class="mt-4 block text-sm font-medium">Title</label>
									<input
										id="gh-title-{issue.id}"
										type="text"
										bind:value={editor.text.title}
										disabled={busy}
										autocomplete="off"
										class="mt-1.5 w-full rounded-lg border border-line-2 bg-surface px-3 py-2 text-sm focus:border-accent focus:outline-none disabled:opacity-60"
									/>

									<label for="gh-body-{issue.id}" class="mt-4 block text-sm font-medium">Description <span class="font-normal text-muted">(Markdown)</span></label>
									<textarea
										id="gh-body-{issue.id}"
										bind:value={editor.text.body}
										disabled={busy}
										rows="12"
										spellcheck="true"
										class="mt-1.5 w-full resize-y rounded-lg border border-line-2 bg-surface px-3 py-2 font-mono text-xs leading-relaxed focus:border-accent focus:outline-none disabled:opacity-60"
									></textarea>
									<p class="mt-1 text-right text-xs text-muted {editor.text.body.length > MAX_ISSUE_BODY ? 'text-danger' : ''}">
										{editor.text.body.length.toLocaleString('en')} / {MAX_ISSUE_BODY.toLocaleString('en')}{#if editor.text.title.length > MAX_ISSUE_TITLE * 0.9} · title {editor.text.title.length} / {MAX_ISSUE_TITLE}{/if}
									</p>

									{#if problem}<p class="mt-1 text-sm text-danger" role="alert">{problem}</p>{/if}

									<div class="mt-4 flex flex-wrap items-center gap-3">
										<button
											type="button"
											onclick={() => createOnGitHub(issue)}
											disabled={busy || problem !== null}
											class="inline-flex cursor-pointer items-center gap-2 rounded-lg bg-accent px-4 py-2 text-sm font-bold text-black transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-50"
										>
											{#if busy}<LoaderCircle class="size-4 animate-spin" aria-hidden="true" /> Creating…{:else}Create on GitHub{/if}
										</button>
										<button type="button" onclick={() => (editor = null)} disabled={busy} class="cursor-pointer rounded-lg border border-line-2 px-4 py-2 text-sm font-medium transition-colors hover:border-muted disabled:cursor-not-allowed disabled:opacity-50">
											Cancel
										</button>
										{#if editor.original}
											{@const original = editor.original}
											<button type="button" onclick={() => editor && (editor.text = { ...original })} disabled={busy || !changed} class="cursor-pointer text-sm text-muted underline-offset-4 transition-colors hover:text-fg hover:underline disabled:cursor-not-allowed disabled:opacity-40 disabled:no-underline">
												Reset to the default text
											</button>
										{/if}
										<span class="text-xs {changed ? 'text-accent' : 'text-muted'}">{changed ? 'Edited' : 'Default text'}</span>
									</div>
								{/if}
							</div>
						{/if}

						{#if fixFor === issue.id}
							<FixPanel {issue} onclose={() => (fixFor = null)} onopened={(number) => fixOpened(issue, number)} />
						{/if}
					</li>
				{/each}
			</ul>

			{#if paging}
				<nav class="mt-4 flex items-center justify-between gap-4" aria-label="Pages">
					<p class="text-sm text-muted" aria-live="polite">
						<span class="font-mono text-fg">{paging.from}–{paging.to}</span> of <span class="font-mono text-fg">{issues.data?.total}</span>
					</p>
					<div class="flex items-center gap-2">
						<button type="button" disabled={!paging.hasPrevious} onclick={() => goToPage(filters.page - 1)} class="inline-flex cursor-pointer items-center gap-1 rounded-lg border border-line-2 bg-surface px-3 py-1.5 text-sm font-medium transition-colors hover:border-muted disabled:cursor-not-allowed disabled:opacity-40">
							<ChevronLeft class="size-4" aria-hidden="true" /> Previous
						</button>
						<span class="hidden text-xs text-muted sm:inline">Page {filters.page} of {paging.pages}</span>
						<button type="button" disabled={!paging.hasNext} onclick={() => goToPage(filters.page + 1)} class="inline-flex cursor-pointer items-center gap-1 rounded-lg border border-line-2 bg-surface px-3 py-1.5 text-sm font-medium transition-colors hover:border-muted disabled:cursor-not-allowed disabled:opacity-40">
							Next <ChevronRight class="size-4" aria-hidden="true" />
						</button>
					</div>
				</nav>
			{/if}
		{/if}
	</section>
</main>
