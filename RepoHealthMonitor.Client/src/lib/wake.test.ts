import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
	ATTEMPT_TIMEOUT_MS,
	RETRY_DELAY_MS,
	SHOW_AFTER_MS,
	SLOW_AFTER_MS,
	WAKE_PROBE_PATH,
	isWakingResponse,
	isWakingStatus,
	probeOnce,
	wakeServer,
	type WakePhase
} from './wake';

const awake = () => Response.json({ role: 'guest', name: null, expiresAt: null });
const status = (code: number) => new Response(null, { status: code });

/** A fetch that answers each call with the next item: a Response, an error to throw, or 'hang' to never answer until aborted. */
function scriptedFetch(...script: (Response | Error | 'hang')[]) {
	return vi.fn((_input: RequestInfo | URL, init?: RequestInit) => {
		const next = script.shift() ?? awake();
		if (next === 'hang') {
			return new Promise<Response>((_, reject) =>
				init?.signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
			);
		}
		return next instanceof Error ? Promise.reject(next) : Promise.resolve(next);
	}) as unknown as typeof fetch & ReturnType<typeof vi.fn>;
}

/** Records phases and whether `ready` has resolved. */
function start(fetchFn: typeof fetch) {
	const phases: WakePhase[] = [];
	const waker = wakeServer({ fetchFn, onPhase: (p) => phases.push(p) });
	let isReady = false;
	waker.ready.then(() => (isReady = true));
	return { waker, phases, ready: () => isReady };
}

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

describe('isWakingStatus', () => {
	it('treats only the proxy answers 502, 503 and 504 as still waking', () => {
		expect([502, 503, 504].map(isWakingStatus)).toEqual([true, true, true]);
		expect([200, 204, 401, 404, 429, 500].map(isWakingStatus)).toEqual([false, false, false, false, false, false]);
	});
});

describe('isWakingResponse', () => {
	const html = (code: number) => new Response('<html></html>', { status: code, headers: { 'content-type': 'text/html' } });
	const problem = (code: number) =>
		new Response('{}', { status: code, headers: { 'content-type': 'application/problem+json' } });

	it('is a proxy answer: 502, 503 or 504 that is not JSON', () => {
		expect([502, 503, 504].map((c) => isWakingResponse(html(c)))).toEqual([true, true, true]);
		expect(isWakingResponse(status(503))).toBe(true);
	});

	it('is a holding page: a 200 that is not JSON', () => {
		expect(isWakingResponse(html(200))).toBe(true);
	});

	it("is never the API's own answer, which is always JSON, including its deliberate 502", () => {
		expect([502, 503, 504].map((c) => isWakingResponse(problem(c)))).toEqual([false, false, false]);
		expect(isWakingResponse(awake())).toBe(false);
	});

	it('is never an empty 204 or another error', () => {
		expect(isWakingResponse(status(204))).toBe(false);
		expect([401, 404, 429, 500].map((c) => isWakingResponse(status(c)))).toEqual([false, false, false, false]);
	});
});

describe('probeOnce', () => {
	it('asks the session endpoint through /api, uncached, for JSON', async () => {
		const fetchFn = scriptedFetch(awake());

		await expect(probeOnce(fetchFn, 1000)).resolves.toBe('ready');
		expect(fetchFn).toHaveBeenCalledWith(
			WAKE_PROBE_PATH,
			expect.objectContaining({ cache: 'no-store', headers: { Accept: 'application/json' } })
		);
		expect(WAKE_PROBE_PATH.startsWith('/api/')).toBe(true);
	});

	it.each([502, 503, 504])('is still waking on %i', async (code) => {
		await expect(probeOnce(scriptedFetch(status(code)), 1000)).resolves.toBe('waking');
	});

	it('is still waking when the network fails', async () => {
		await expect(probeOnce(scriptedFetch(new TypeError('Failed to fetch')), 1000)).resolves.toBe('waking');
	});

	it('is still waking when a 200 is a holding page rather than the API', async () => {
		const page = new Response('<html>starting…</html>', { headers: { 'content-type': 'text/html' } });
		await expect(probeOnce(scriptedFetch(page), 1000)).resolves.toBe('waking');
	});

	it('counts other errors as awake: the API answered, and the app shows its own errors', async () => {
		await expect(probeOnce(scriptedFetch(status(500)), 1000)).resolves.toBe('ready');
		await expect(probeOnce(scriptedFetch(status(429)), 1000)).resolves.toBe('ready');
	});

	it('gives up on a request that hangs, and calls it still waking', async () => {
		const result = probeOnce(scriptedFetch('hang'), 1000);
		await vi.advanceTimersByTimeAsync(1000);
		await expect(result).resolves.toBe('waking');
	});
});

describe('wakeServer', () => {
	it('never shows the screen when the API answers at once', async () => {
		const { phases, ready } = start(scriptedFetch(awake()));

		await vi.advanceTimersByTimeAsync(SLOW_AFTER_MS * 2);
		expect(ready()).toBe(true);
		expect(phases).toEqual(['ready']);
	});

	it('never shows the screen when the API answers just before the delay', async () => {
		const fetchFn = vi.fn(
			() => new Promise<Response>((resolve) => setTimeout(() => resolve(awake()), SHOW_AFTER_MS - 50))
		) as unknown as typeof fetch;
		const { phases, ready } = start(fetchFn);

		await vi.advanceTimersByTimeAsync(SHOW_AFTER_MS * 2);
		expect(ready()).toBe(true);
		expect(phases).toEqual(['ready']);
	});

	it('shows the screen after the delay and keeps asking until the API is up', async () => {
		const fetchFn = scriptedFetch(status(503), new TypeError('Failed to fetch'), status(502), awake());
		const { phases, ready } = start(fetchFn);

		await vi.advanceTimersByTimeAsync(SHOW_AFTER_MS - 1);
		expect(phases).toEqual([]);
		await vi.advanceTimersByTimeAsync(1);
		expect(phases).toEqual(['waking']);
		expect(ready()).toBe(false);

		await vi.advanceTimersByTimeAsync(RETRY_DELAY_MS * 3);
		expect(fetchFn).toHaveBeenCalledTimes(4);
		expect(ready()).toBe(true);
		expect(phases).toEqual(['waking', 'ready']);
	});

	it('starts a new request when one hangs', async () => {
		const fetchFn = scriptedFetch('hang', awake());
		const { ready } = start(fetchFn);

		await vi.advanceTimersByTimeAsync(ATTEMPT_TIMEOUT_MS + RETRY_DELAY_MS);
		expect(fetchFn).toHaveBeenCalledTimes(2);
		expect(ready()).toBe(true);
	});

	it('says it is taking longer after two minutes, and keeps asking', async () => {
		const fetchFn = vi.fn(async () => status(503)) as unknown as typeof fetch & ReturnType<typeof vi.fn>;
		const { phases, ready } = start(fetchFn);

		await vi.advanceTimersByTimeAsync(SLOW_AFTER_MS - 1);
		expect(phases).toEqual(['waking']);
		await vi.advanceTimersByTimeAsync(1);
		expect(phases).toEqual(['waking', 'slow']);

		const asked = fetchFn.mock.calls.length;
		await vi.advanceTimersByTimeAsync(RETRY_DELAY_MS * 5);
		expect(fetchFn.mock.calls.length).toBeGreaterThan(asked);
		expect(ready()).toBe(false);
	});

	it('Retry asks again at once and starts the two-minute clock again', async () => {
		const fetchFn = vi.fn(async () => status(503)) as unknown as typeof fetch & ReturnType<typeof vi.fn>;
		const { waker, phases } = start(fetchFn);

		await vi.advanceTimersByTimeAsync(SLOW_AFTER_MS);
		expect(phases.at(-1)).toBe('slow');

		const asked = fetchFn.mock.calls.length;
		waker.retry();
		await vi.advanceTimersByTimeAsync(0);
		expect(fetchFn.mock.calls.length).toBe(asked + 1);
		expect(phases.at(-1)).toBe('waking');

		await vi.advanceTimersByTimeAsync(SLOW_AFTER_MS - 1);
		expect(phases.at(-1)).toBe('waking');
		await vi.advanceTimersByTimeAsync(1);
		expect(phases.at(-1)).toBe('slow');
	});

	it('Retry does not start a second request while one is on its way', async () => {
		const fetchFn = scriptedFetch('hang', awake());
		const { waker, ready } = start(fetchFn);

		await vi.advanceTimersByTimeAsync(SHOW_AFTER_MS);
		waker.retry();
		await vi.advanceTimersByTimeAsync(0);
		expect(fetchFn).toHaveBeenCalledTimes(1);

		await vi.advanceTimersByTimeAsync(ATTEMPT_TIMEOUT_MS + RETRY_DELAY_MS);
		expect(ready()).toBe(true);
	});

	it('leaves no timers behind once the API is up', async () => {
		const { phases } = start(scriptedFetch(status(503), awake()));

		await vi.advanceTimersByTimeAsync(RETRY_DELAY_MS + SHOW_AFTER_MS);
		expect(phases.at(-1)).toBe('ready');
		expect(vi.getTimerCount()).toBe(0);
	});
});
