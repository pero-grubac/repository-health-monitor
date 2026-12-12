import { mount, unmount } from 'svelte';
import WakingScreen from '#lib/components/WakingScreen.svelte';
import { wakeServer } from '#lib/wake.ts';

/**
 * Waits until the API is awake, showing the waking screen meanwhile if it takes more than a moment. Runs before the app
 * itself starts (see hooks.client.ts), so the screen is mounted by hand, next to where the app will go, and removed after.
 */
export async function waitForServer(): Promise<void> {
	const props = $state({ slow: false, onretry: () => {} });
	let screen: ReturnType<typeof mount> | null = null;

	const waker = wakeServer({
		onPhase(phase) {
			if (phase === 'ready') return;
			props.slow = phase === 'slow';
			screen ??= mount(WakingScreen, { target: document.body, props });
		}
	});
	props.onretry = () => waker.retry();

	await waker.ready;
	if (screen) await unmount(screen);
}
