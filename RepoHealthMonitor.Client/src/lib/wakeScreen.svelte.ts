import { mount, unmount } from 'svelte';
import WakingScreen from '#lib/components/WakingScreen.svelte';
import { wakeServer } from '#lib/wake.ts';

/** The wait in progress, shared by everything that needs the API meanwhile, so there is one screen and one set of requests. */
let pending: Promise<void> | null = null;

/**
 * Waits until the API is awake, showing the waking screen meanwhile if it takes more than a moment. Runs before the app
 * starts (see hooks.client.ts), and again whenever a request finds the API asleep later on. The screen is mounted by hand,
 * over whatever is on the page, and removed after.
 */
export function waitForServer(): Promise<void> {
	pending ??= showUntilAwake().finally(() => (pending = null));
	return pending;
}

async function showUntilAwake(): Promise<void> {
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
