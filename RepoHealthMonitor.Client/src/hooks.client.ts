import type { ClientInit } from '@sveltejs/kit/hooks';
// The waking screen shows before the root layout, which loads these, so it needs them itself (they are only loaded once).
import './app.css';
import '@fontsource/space-mono/latin-400.css';
import '@fontsource/space-mono/latin-700.css';
import '@fontsource/dm-sans/latin-300.css';
import '@fontsource/dm-sans/latin-500.css';
import '@fontsource/dm-sans/latin-700.css';
import { setWakeHandler } from '#lib/api/client.ts';
import { waitForServer } from '#lib/wakeScreen.svelte.ts';

/**
 * SvelteKit waits for this before it runs any load function or renders any page, for guests, friends and the admin
 * alike. So nothing asks the API before it is awake: no login redirect from a session check that timed out, no errors.
 */
export const init: ClientInit = () => {
	// Later on too: a tab left open while the API went back to sleep gets the same screen, and its requests wait and retry.
	setWakeHandler(waitForServer);
	return waitForServer();
};
