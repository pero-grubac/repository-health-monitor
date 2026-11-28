<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';
	import { Check, Copy, KeyRound } from 'lucide-svelte';
	import { createPasscode, getPasscodes, revokePasscode } from '#lib/api/admin.ts';
	import type { CreatedPasscode } from '#lib/api/types.ts';
	import { copyText } from '#lib/clipboard.ts';
	import { formatDateTime, formatRelative } from '#lib/format.ts';
	import {
		DEFAULT_LIFETIME_HOURS,
		LIFETIMES,
		MAX_LABEL_LENGTH,
		STATUS_META,
		labelError,
		shareMessage,
		sortPasscodes
	} from '#lib/passcodes.ts';
	import { queryClient } from '#lib/query.ts';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import Skeleton from '#lib/components/Skeleton.svelte';

	const KEY = ['admin', 'passcodes'];

	const passcodes = createQuery(() => ({ queryKey: KEY, queryFn: ({ signal }) => getPasscodes(signal), staleTime: 15_000 }));
	const list = $derived(sortPasscodes(passcodes.data ?? []));

	let label = $state('');
	let hours = $state(DEFAULT_LIFETIME_HOURS);
	let creating = $state(false);
	let createError = $state<string | null>(null);
	let touched = $state(false);

	/** The code of the passcode just created. The server never shows it again, so it lives only here. */
	let created = $state<CreatedPasscode | null>(null);
	let copied = $state<'code' | 'message' | null>(null);
	let copyFailed = $state(false);

	/** The passcode whose revoke button was pressed once: a second press confirms. */
	let confirming = $state<number | null>(null);
	let revoking = $state<number | null>(null);
	let listError = $state<string | null>(null);

	const problem = $derived(touched ? labelError(label) : null);

	async function create(event: SubmitEvent) {
		event.preventDefault();
		touched = true;
		if (labelError(label) || creating) return;

		creating = true;
		createError = null;
		created = null;
		try {
			created = await createPasscode(label.trim(), hours);
			label = '';
			touched = false;
			copied = null;
			copyFailed = false;
			await queryClient.invalidateQueries({ queryKey: KEY });
		} catch (error) {
			createError = error instanceof Error ? error.message : 'Could not create the passcode.';
		} finally {
			creating = false;
		}
	}

	async function copy(kind: 'code' | 'message') {
		if (!created) return;
		const text = kind === 'code' ? created.code : shareMessage(created.code, window.location.origin, created.expiresAt);
		const ok = await copyText(text);
		copied = ok ? kind : null;
		copyFailed = !ok;
		if (ok) setTimeout(() => (copied = null), 2500);
	}

	async function revoke(id: number) {
		revoking = id;
		listError = null;
		try {
			await revokePasscode(id);
			confirming = null;
			await queryClient.invalidateQueries({ queryKey: KEY });
		} catch (error) {
			listError = error instanceof Error ? error.message : 'Could not revoke the passcode.';
		} finally {
			revoking = null;
		}
	}

	const expiryText = (p: { status: string; expiresAt: string }) =>
		p.status === 'Active' ? `Ends ${formatRelative(p.expiresAt)}` : p.status === 'Expired' ? `Ended ${formatRelative(p.expiresAt)}` : 'Cut off early';
</script>

<svelte:head><title>Passcodes · RepoHealth admin</title></svelte:head>

<main class="mx-auto max-w-4xl px-4 py-8 sm:px-8">
	<header>
		<h1 class="font-mono text-2xl font-bold">Passcodes</h1>
		<p class="mt-1 max-w-2xl text-sm text-muted">
			Give someone a passcode and they can see every repository you have shared with friends, with full check details, until it ends.
			Revoking a passcode cuts off anyone using it immediately.
		</p>
	</header>

	<form onsubmit={create} class="mt-6 rounded-xl border border-line bg-surface p-6" aria-labelledby="new-heading" novalidate>
		<h2 id="new-heading" class="font-mono text-sm font-bold">New passcode</h2>

		<div class="mt-4 grid gap-4 sm:grid-cols-[minmax(0,1fr)_180px_auto] sm:items-end">
			<div>
				<label for="label" class="block text-sm font-medium">Who is it for?</label>
				<input id="label" type="text" bind:value={label} maxlength={MAX_LABEL_LENGTH + 20} placeholder="e.g. Anna, recruiter at Acme" autocomplete="off" aria-invalid={problem ? 'true' : undefined} aria-describedby={problem ? 'label-error' : undefined} onblur={() => (touched = true)} class="mt-2 w-full rounded-lg border bg-bg px-3 py-2 text-sm placeholder:text-muted focus:outline-none {problem ? 'border-danger' : 'border-line-2 focus:border-accent'}" />
			</div>
			<div>
				<label for="lifetime" class="block text-sm font-medium">Works for</label>
				<select id="lifetime" bind:value={hours} class="mt-2 w-full cursor-pointer rounded-lg border border-line-2 bg-bg px-3 py-2 text-sm focus:border-accent focus:outline-none">
					{#each LIFETIMES as lifetime (lifetime.hours)}<option value={lifetime.hours}>{lifetime.label}</option>{/each}
				</select>
			</div>
			<button type="submit" disabled={creating} class="inline-flex cursor-pointer items-center justify-center gap-2 rounded-lg bg-accent px-5 py-2 text-sm font-bold text-black transition-opacity hover:opacity-90 disabled:cursor-progress disabled:opacity-60">
				<KeyRound class="size-4" aria-hidden="true" /> {creating ? 'Creating…' : 'Create'}
			</button>
		</div>
		{#if problem}<p id="label-error" class="mt-2 text-xs text-danger" role="alert">{problem}</p>{/if}
		{#if createError}<p class="mt-3 text-sm text-danger" role="alert">{createError}</p>{/if}
	</form>

	{#if created}
		<section class="mt-4 rounded-xl border border-accent/40 bg-accent/5 p-6" aria-labelledby="created-heading">
			<h2 id="created-heading" class="font-mono text-sm font-bold">Passcode for {created.label}</h2>
			<p class="mt-1 text-sm text-warn">Copy it now. For security it is stored only as a hash, so it cannot be shown again.</p>

			<p class="mt-4 rounded-lg border border-line-2 bg-bg px-4 py-4 text-center font-mono text-2xl font-bold tracking-widest break-all select-all" aria-label="Passcode {created.code.split('').join(' ')}">{created.code}</p>
			<p class="mt-2 text-center text-xs text-muted">Works until {formatDateTime(created.expiresAt)}</p>

			<div class="mt-4 flex flex-wrap items-center justify-center gap-3">
				<button type="button" onclick={() => copy('code')} class="inline-flex cursor-pointer items-center gap-2 rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted">
					{#if copied === 'code'}<Check class="size-4 text-accent" aria-hidden="true" /> Copied{:else}<Copy class="size-4" aria-hidden="true" /> Copy code{/if}
				</button>
				<button type="button" onclick={() => copy('message')} class="inline-flex cursor-pointer items-center gap-2 rounded-lg border border-line-2 bg-surface px-4 py-2 text-sm font-medium transition-colors hover:border-muted">
					{#if copied === 'message'}<Check class="size-4 text-accent" aria-hidden="true" /> Copied{:else}<Copy class="size-4" aria-hidden="true" /> Copy a message to send{/if}
				</button>
				<button type="button" onclick={() => (created = null)} class="cursor-pointer text-sm text-muted transition-colors hover:text-fg">I have copied it</button>
			</div>
			{#if copyFailed}<p class="mt-3 text-center text-xs text-danger" role="alert">Your browser blocked copying. Select the code above and copy it by hand.</p>{/if}
		</section>
	{/if}

	<section class="mt-8" aria-labelledby="list-heading">
		<h2 id="list-heading" class="font-mono text-sm font-bold">All passcodes</h2>
		{#if listError}<p class="mt-3 text-sm text-danger" role="alert">{listError}</p>{/if}

		{#if passcodes.isError}
			<div class="mt-4"><ErrorState title="Could not load the passcodes" message={passcodes.error.message} onretry={() => passcodes.refetch()} /></div>
		{:else if passcodes.isPending}
			<div class="mt-4 space-y-3">{#each { length: 3 } as _, i (i)}<Skeleton class="h-16 rounded-xl" />{/each}</div>
		{:else if list.length === 0}
			<div class="mt-4"><EmptyState title="No passcodes yet" message="Create one above to let a friend in." /></div>
		{:else}
			<ul class="mt-4 divide-y divide-line overflow-hidden rounded-xl border border-line bg-surface">
				{#each list as p (p.id)}
					{@const meta = STATUS_META[p.status]}
					<li class="flex flex-col gap-3 px-5 py-4 sm:flex-row sm:items-center sm:justify-between {p.status === 'Active' ? '' : 'opacity-75'}">
						<div class="min-w-0">
							<p class="flex flex-wrap items-center gap-x-3 gap-y-1">
								<span class="truncate text-sm font-medium">{p.label}</span>
								<span class="inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 font-mono text-[11px] font-bold {meta.badge}"><span class="size-1.5 rounded-full {meta.dot}" aria-hidden="true"></span>{meta.label}</span>
							</p>
							<p class="mt-1 text-xs text-muted">
								{expiryText(p)} · created {formatRelative(p.createdAt)} ·
								{#if p.redeemCount === 0}never used{:else}used {p.redeemCount} {p.redeemCount === 1 ? 'time' : 'times'}, last {formatRelative(p.lastUsedAt)}{/if}
							</p>
						</div>

						{#if p.status === 'Active'}
							{#if confirming === p.id}
								<div class="flex items-center gap-2">
									<button type="button" onclick={() => revoke(p.id)} disabled={revoking === p.id} class="cursor-pointer rounded-lg bg-danger px-3 py-1.5 text-xs font-bold text-white transition-opacity hover:opacity-90 disabled:opacity-60">
										{revoking === p.id ? 'Revoking…' : 'Yes, cut off access'}
									</button>
									<button type="button" onclick={() => (confirming = null)} class="cursor-pointer text-xs text-muted transition-colors hover:text-fg">Cancel</button>
								</div>
							{:else}
								<button type="button" onclick={() => (confirming = p.id)} class="cursor-pointer self-start rounded-lg border border-line-2 px-3 py-1.5 text-xs font-medium transition-colors hover:border-danger hover:text-danger sm:self-auto">Revoke</button>
							{/if}
						{/if}
					</li>
				{/each}
			</ul>
		{/if}
	</section>
</main>
