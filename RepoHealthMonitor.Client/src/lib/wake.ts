/**
 * The API runs on Render's free tier, which stops it after 15 minutes without traffic. The first visit after that waits
 * while Render starts it again, which takes up to a minute. Before the app starts, it asks the API whether it is up, and
 * keeps asking until it is, so the visitor sees a "waking up" screen instead of an empty page or a wall of errors.
 */

/**
 * Asked through the same /api path as everything else, so it goes through the Vercel rewrite (or the Vite proxy) like
 * the app's own requests. /health would be cheaper still, but it is outside /api and Vercel does not forward it.
 * /api/auth/me is open to everyone, never cached and not rate limited, and the app asks it before every protected page anyway.
 */
export const WAKE_PROBE_PATH = '/api/auth/me';

/** Show the screen only if the API has not answered by then, so a normal visit does not flash it. */
export const SHOW_AFTER_MS = 700;
/** After this long without an answer, say so and offer Retry. */
export const SLOW_AFTER_MS = 2 * 60 * 1000;
/** One request gives up after this, and the next one starts. */
export const ATTEMPT_TIMEOUT_MS = 15_000;
/** Pause between a failed request and the next. */
export const RETRY_DELAY_MS = 2_000;

/** checking: asked, but too soon to show anything. waking: the screen is up. slow: past SLOW_AFTER_MS. ready: start the app. */
export type WakePhase = 'checking' | 'waking' | 'slow' | 'ready';

/**
 * Proxies in front of a sleeping or starting API answer 502, 503 or 504. Anything else came from the API itself, so it
 * is awake: even an error is the app's to show (the API sends 502 on purpose only from GitHub actions, never from here).
 */
export function isWakingStatus(status: number): boolean {
	return status === 502 || status === 503 || status === 504;
}

/**
 * One request. A network error or timeout means still waking. So does a successful answer that is not JSON: that is a
 * holding page from the hosting, not the API, which always answers this path with JSON.
 */
export async function probeOnce(fetchFn: typeof fetch, timeoutMs: number): Promise<'ready' | 'waking'> {
	const controller = new AbortController();
	const timer = setTimeout(() => controller.abort(), timeoutMs);
	try {
		const response = await fetchFn(WAKE_PROBE_PATH, {
			headers: { Accept: 'application/json' },
			cache: 'no-store',
			signal: controller.signal
		});
		if (isWakingStatus(response.status)) return 'waking';
		if (response.ok && !(response.headers.get('content-type') ?? '').includes('json')) return 'waking';
		return 'ready';
	} catch {
		return 'waking';
	} finally {
		clearTimeout(timer);
	}
}

export interface WakeOptions {
	fetchFn?: typeof fetch;
	/** Called on every phase change, starting with the first move away from checking. */
	onPhase?: (phase: WakePhase) => void;
	showAfterMs?: number;
	slowAfterMs?: number;
	attemptTimeoutMs?: number;
	retryDelayMs?: number;
}

export interface WakeController {
	/** Resolves once the API has answered. Never rejects: it keeps asking until then. */
	readonly ready: Promise<void>;
	/** Asks again now instead of after the pause, and starts the "taking longer" clock again. */
	retry(): void;
}

/** Starts asking the API right away and keeps asking until it answers. */
export function wakeServer(options: WakeOptions = {}): WakeController {
	const {
		fetchFn = (input, init) => fetch(input, init),
		onPhase = () => {},
		showAfterMs = SHOW_AFTER_MS,
		slowAfterMs = SLOW_AFTER_MS,
		attemptTimeoutMs = ATTEMPT_TIMEOUT_MS,
		retryDelayMs = RETRY_DELAY_MS
	} = options;

	let phase: WakePhase = 'checking';
	const setPhase = (next: WakePhase) => {
		if (phase === next) return;
		phase = next;
		onPhase(next);
	};

	const showTimer = setTimeout(() => setPhase('waking'), showAfterMs);
	const startSlowClock = () => setTimeout(() => setPhase('slow'), slowAfterMs);
	let slowTimer = startSlowClock();

	// The pause between requests, and a way to end it early.
	let endPause: (() => void) | null = null;
	const pause = () =>
		new Promise<void>((resolve) => {
			const timer = setTimeout(done, retryDelayMs);
			function done() {
				clearTimeout(timer);
				endPause = null;
				resolve();
			}
			endPause = done;
		});

	const ready = (async () => {
		while ((await probeOnce(fetchFn, attemptTimeoutMs)) === 'waking') await pause();
		clearTimeout(showTimer);
		clearTimeout(slowTimer);
		setPhase('ready');
	})();

	return {
		ready,
		retry() {
			if (phase === 'ready') return;
			clearTimeout(slowTimer);
			slowTimer = startSlowClock();
			if (phase === 'slow') setPhase('waking');
			// A request already on its way is the best chance there is: let it run rather than start a second one.
			endPause?.();
		}
	};
}
