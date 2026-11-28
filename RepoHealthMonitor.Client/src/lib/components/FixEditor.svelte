<script lang="ts">
	import { Copy, ExternalLink, GitPullRequestDraft, LoaderCircle } from 'lucide-svelte';
	import { openFixPullRequest } from '#lib/api/admin.ts';
	import type { AdminIssue, FixPreview } from '#lib/api/types.ts';
	import { copyText } from '#lib/clipboard.ts';
	import { ACTION_LABEL, MAX_FILE, MAX_PR_BODY, committableFiles, copyOnlyFiles, editProblem, fileBoxLabel, initialEdit, isEdited, toRequest } from '#lib/fixes.ts';
	import { asSentence, safeExternalUrl } from '#lib/format.ts';

	interface Props {
		issue: AdminIssue;
		preview: FixPreview;
		onclose: () => void;
		onopened: (number: number, url: string) => void;
	}

	let { issue, preview, onclose, onopened }: Props = $props();

	// Read once, on purpose: what is typed into the boxes is the admin's own copy. The panel starts from the suggestion
	// and never syncs back to it.
	// svelte-ignore state_referenced_locally
	const original = initialEdit(preview);
	// svelte-ignore state_referenced_locally
	let edit = $state(initialEdit(preview));

	let busy = $state(false);
	let error = $state<string | null>(null);
	let copied = $state<'yes' | 'failed' | null>(null);

	const problem = $derived(editProblem(edit));
	const changed = $derived(isEdited(edit, original));
	const committable = $derived(committableFiles(preview));
	const copyOnly = $derived(copyOnlyFiles(preview));
	const existingUrl = $derived(preview.pullRequestUrl ? safeExternalUrl(preview.pullRequestUrl) : null);

	async function open() {
		if (busy || problem || !preview.canOpenPullRequest) return;

		busy = true;
		error = null;
		try {
			const opened = await openFixPullRequest(issue.id, toRequest(edit));
			onopened(opened.number, opened.url);
		} catch (e) {
			// The panel stays open with the text exactly as it was written.
			error = asSentence(e instanceof Error ? e.message : 'Could not open the pull request');
		} finally {
			busy = false;
		}
	}

	function reset() {
		edit = initialEdit(preview);
	}

	async function copyDescription() {
		copied = (await copyText(preview.suggestedDescription ?? '')) ? 'yes' : 'failed';
	}

	let copiedFile = $state<string | null>(null);
	async function copyFile(path: string, content: string) {
		copiedFile = (await copyText(content)) ? path : null;
	}

	const field = 'mt-1.5 w-full rounded-lg border border-line-2 bg-surface px-3 py-2 text-sm focus:border-accent focus:outline-none disabled:opacity-60';
</script>

{#if !preview.available}
	<p class="text-sm text-muted">{preview.reason ?? 'There is no suggestion for this problem.'}</p>
	<button type="button" onclick={onclose} class="mt-3 cursor-pointer text-sm text-muted transition-colors hover:text-fg">Close</button>
{:else}
	<p class="text-sm">{preview.summary}</p>
	<p class="mt-1 text-xs text-muted">Made from templates, not by AI. Read it, change what you like, and nothing happens until you open it.</p>

	{#if preview.suggestedDescription}
		<div class="mt-4 rounded-lg border border-line bg-surface p-3">
			<p class="text-xs font-medium tracking-wider text-muted uppercase">Suggested description</p>
			<p class="mt-1.5 text-sm">{preview.suggestedDescription}</p>
			<p class="mt-2 text-xs text-muted">A description is a setting on GitHub, not a file, so it cannot go in a pull request. Copy it, then set it under <em>About</em> on the repository's page.</p>
			<button type="button" onclick={copyDescription} class="mt-3 inline-flex cursor-pointer items-center gap-2 rounded-lg border border-line-2 bg-surface-2 px-3 py-1.5 text-xs font-medium transition-colors hover:border-muted">
				<Copy class="size-3.5" aria-hidden="true" /> {copied === 'yes' ? 'Copied' : 'Copy the description'}
			</button>
			{#if copied === 'failed'}<span class="ml-3 text-xs text-danger" role="alert">Could not copy. Select the text above instead.</span>{/if}
		</div>
	{/if}

	{#each edit.files as file, i (file.path)}
		<div class="mt-4">
			<div class="flex flex-wrap items-center gap-x-3 gap-y-1">
				<span class="font-mono text-sm font-bold">{file.path}</span>
				<span class="rounded-full border border-line-2 px-2 py-0.5 text-[10px] font-medium tracking-wide text-muted uppercase">{ACTION_LABEL[file.action]}</span>
			</div>
			<p class="mt-1 text-xs text-muted">{committable[i]?.explanation}</p>

			<label for="fix-file-{issue.id}-{i}" class="mt-3 block text-sm font-medium">{fileBoxLabel(file.action)}</label>
			<textarea
				id="fix-file-{issue.id}-{i}"
				bind:value={file.content}
				disabled={busy}
				rows="14"
				spellcheck="false"
				class="{field} resize-y font-mono text-xs leading-relaxed"
			></textarea>
			{#if file.content.length > MAX_FILE * 0.9}
				<p class="mt-1 text-right text-xs {file.content.length > MAX_FILE ? 'text-danger' : 'text-muted'}">{file.content.length.toLocaleString('en')} / {MAX_FILE.toLocaleString('en')}</p>
			{/if}
		</div>
	{/each}

	{#each copyOnly as file (file.path)}
		<div class="mt-4 rounded-lg border border-line bg-surface p-3">
			<div class="flex flex-wrap items-center gap-x-3 gap-y-1">
				<span class="font-mono text-sm font-bold">{file.path}</span>
				<span class="rounded-full border border-line-2 px-2 py-0.5 text-[10px] font-medium tracking-wide text-muted uppercase">Copy only</span>
			</div>
			<p class="mt-1 text-xs text-muted">{file.explanation}</p>
			<p class="mt-1 text-xs text-muted">
				This app never writes to <span class="font-mono">.github/</span>, so it is not in the pull request. Copy it and add it yourself, so a workflow only ever runs because you put it there.
			</p>
			<textarea readonly rows="10" spellcheck="false" aria-label="{file.path} (read only)" value={file.content} class="{field} resize-y font-mono text-xs leading-relaxed"></textarea>
			<button type="button" onclick={() => copyFile(file.path, file.content)} class="mt-3 inline-flex cursor-pointer items-center gap-2 rounded-lg border border-line-2 bg-surface-2 px-3 py-1.5 text-xs font-medium transition-colors hover:border-muted">
				<Copy class="size-3.5" aria-hidden="true" /> {copiedFile === file.path ? 'Copied' : 'Copy the file'}
			</button>
		</div>
	{/each}

	{#if committable.length > 0}
		<div class="mt-5 border-t border-line pt-4">
			{#if preview.pullRequestNumber !== null}
				<p class="flex flex-wrap items-center gap-2 text-sm">
					<GitPullRequestDraft class="size-4 text-accent" aria-hidden="true" />
					A draft pull request was already opened for this:
					{#if existingUrl}
						<a href={existingUrl} target="_blank" rel="noopener noreferrer" class="inline-flex items-center gap-1 font-medium text-accent underline-offset-4 hover:underline">
							#{preview.pullRequestNumber} <ExternalLink class="size-3.5" aria-hidden="true" />
						</a>
					{:else}
						<span>#{preview.pullRequestNumber}</span>
					{/if}
				</p>
			{:else}
				<p class="text-sm font-medium">The pull request</p>
				<p class="mt-1 text-xs text-muted">
					It opens as a <strong class="text-fg/90">draft</strong> on a new branch, <span class="font-mono text-fg/90">{preview.pullRequest?.branch}</span>. Your main branch is never touched,
					a draft cannot be merged on GitHub until you mark it ready for review, and this app never merges anything. You review it and merge it yourself.
				</p>

				<label for="fix-title-{issue.id}" class="mt-4 block text-sm font-medium">Title</label>
				<input id="fix-title-{issue.id}" type="text" bind:value={edit.title} disabled={busy} autocomplete="off" class={field} />

				<label for="fix-body-{issue.id}" class="mt-4 block text-sm font-medium">Description <span class="font-normal text-muted">(Markdown)</span></label>
				<textarea id="fix-body-{issue.id}" bind:value={edit.body} disabled={busy} rows="8" class="{field} resize-y font-mono text-xs leading-relaxed"></textarea>
				{#if edit.body.length > MAX_PR_BODY * 0.9}
					<p class="mt-1 text-right text-xs {edit.body.length > MAX_PR_BODY ? 'text-danger' : 'text-muted'}">{edit.body.length.toLocaleString('en')} / {MAX_PR_BODY.toLocaleString('en')}</p>
				{/if}

				{#if problem}<p class="mt-2 text-sm text-danger" role="alert">{problem}</p>{/if}
				{#if error}<p class="mt-2 text-sm text-danger" role="alert">{error}</p>{/if}

				<div class="mt-4 flex flex-wrap items-center gap-3">
					<button
						type="button"
						onclick={open}
						disabled={busy || problem !== null || !preview.canOpenPullRequest}
						class="inline-flex cursor-pointer items-center gap-2 rounded-lg bg-accent px-4 py-2 text-sm font-bold text-black transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-50"
					>
						{#if busy}<LoaderCircle class="size-4 animate-spin" aria-hidden="true" /> Opening…{:else}<GitPullRequestDraft class="size-4" aria-hidden="true" /> Open draft pull request{/if}
					</button>
					<button type="button" onclick={reset} disabled={busy || !changed} class="cursor-pointer text-sm text-muted underline-offset-4 transition-colors hover:text-fg hover:underline disabled:cursor-not-allowed disabled:opacity-40 disabled:no-underline">
						Reset to the suggestion
					</button>
					<span class="text-xs {changed ? 'text-accent' : 'text-muted'}">{changed ? 'Edited' : 'As suggested'}</span>
				</div>

				{#if !preview.canOpenPullRequest}
					<p class="mt-3 text-xs text-muted">
						To open pull requests from here, set <code class="font-mono text-fg/80">GitHub:FixesToken</code> to a token with Contents and Pull requests read and write. See the README.
					</p>
				{/if}
			{/if}
		</div>
	{/if}

	<button type="button" onclick={onclose} disabled={busy} class="mt-4 cursor-pointer rounded-lg border border-line-2 px-4 py-2 text-sm font-medium transition-colors hover:border-muted disabled:cursor-not-allowed disabled:opacity-50">
		Close
	</button>
{/if}
