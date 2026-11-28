<script lang="ts">
	import type { AdminRepo } from '#lib/api/types.ts';
	import { VISIBILITY_META, visibilityOf } from '#lib/adminRepos.ts';

	let { repo }: { repo: Pick<AdminRepo, 'isPrivate' | 'isTracked' | 'isPublic' | 'isFriendVisible'> } = $props();

	const meta = $derived(VISIBILITY_META[visibilityOf(repo)]);
</script>

<span
	class="inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 font-mono text-[11px] font-bold tracking-wide whitespace-nowrap {meta.badge}"
	title={meta.description}
>
	<span class="size-1.5 rounded-full {meta.dot}" aria-hidden="true"></span>
	{meta.label}
</span>
