<script lang="ts">
	import type { HealthStatus } from '#lib/api/types.ts';
	import { STATUS_META } from '#lib/status.ts';

	let { status }: { status: HealthStatus | null } = $props();

	const meta = $derived(status ? STATUS_META[status] : null);
</script>

<span
	class="inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 font-mono text-[11px] font-bold tracking-wide {meta
		? meta.badge
		: 'border-line-2 text-muted'}"
>
	<span class="size-1.5 rounded-full {meta ? meta.dot : 'bg-muted'}" aria-hidden="true"></span>
	{meta?.label ?? 'Not scanned'}
</span>
