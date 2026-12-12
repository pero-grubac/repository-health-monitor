import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, apiGet, apiSend, setWakeHandler } from './client';

const json = (body: unknown = { ok: true }) => Response.json(body);
const proxy = (status: number) => new Response('<html>Bad gateway</html>', { status, headers: { 'content-type': 'text/html' } });
const holdingPage = () => new Response('<html>Starting…</html>', { headers: { 'content-type': 'text/html' } });
const problem = (status: number, detail: string) =>
	new Response(JSON.stringify({ title: 'GitHub refused', detail }), {
		status,
		headers: { 'content-type': 'application/problem+json' }
	});

/** A global fetch that answers each call with the next item: a Response or an error to throw. The last one repeats. */
function scriptFetch(...script: (Response | Error)[]) {
	const fn = vi.fn(async () => {
		const next = script.length > 1 ? script.shift()! : script[0];
		if (next instanceof Error) throw next;
		return next.clone();
	});
	vi.stubGlobal('fetch', fn);
	return fn;
}

/** A wake handler that resolves at once, as if the API had just woken up. */
function wakeHandler() {
	const fn = vi.fn(async () => {});
	setWakeHandler(fn);
	return fn;
}

afterEach(() => {
	setWakeHandler(null);
	vi.unstubAllGlobals();
});

describe('a read that finds the API asleep', () => {
	it.each([502, 503, 504])('waits for it on a %i from the proxy, then asks again', async (status) => {
		const fetchMock = scriptFetch(proxy(status), json({ role: 'admin' }));
		const wait = wakeHandler();

		await expect(apiGet('/api/auth/me')).resolves.toEqual({ role: 'admin' });
		expect(wait).toHaveBeenCalledTimes(1);
		expect(fetchMock).toHaveBeenCalledTimes(2);
	});

	it('waits on a network error', async () => {
		scriptFetch(new TypeError('Failed to fetch'), json());
		const wait = wakeHandler();

		await expect(apiGet('/api/x')).resolves.toEqual({ ok: true });
		expect(wait).toHaveBeenCalledTimes(1);
	});

	it('waits on a 200 that is a holding page rather than the API', async () => {
		scriptFetch(holdingPage(), json());
		const wait = wakeHandler();

		await expect(apiGet('/api/x')).resolves.toEqual({ ok: true });
		expect(wait).toHaveBeenCalledTimes(1);
	});

	it('does not wait when the API answers', async () => {
		scriptFetch(json());
		const wait = wakeHandler();

		await apiGet('/api/x');
		expect(wait).not.toHaveBeenCalled();
	});

	it('never waits on the API\'s own 502, which explains that GitHub refused something', async () => {
		const fetchMock = scriptFetch(problem(502, 'GitHub is down.'));
		const wait = wakeHandler();

		await expect(apiGet('/api/admin/issues/1/fix')).rejects.toMatchObject({ status: 502, message: 'GitHub is down.' });
		expect(wait).not.toHaveBeenCalled();
		expect(fetchMock).toHaveBeenCalledTimes(1);
	});

	it('never waits on the API\'s own errors', async () => {
		scriptFetch(new Response(null, { status: 500 }));
		const wait = wakeHandler();

		await expect(apiGet('/api/x')).rejects.toMatchObject({ status: 500 });
		expect(wait).not.toHaveBeenCalled();
	});

	it('gives up after two waits when the API is up but this request still gets no answer of its own', async () => {
		const fetchMock = scriptFetch(proxy(504));
		const wait = wakeHandler();

		await expect(apiGet('/api/x')).rejects.toMatchObject({ status: 504 });
		expect(wait).toHaveBeenCalledTimes(2);
		expect(fetchMock).toHaveBeenCalledTimes(3);
	});

	it('reports a holding page it gave up on as an unreachable server, not a parse error', async () => {
		scriptFetch(holdingPage());
		wakeHandler();

		const error = await apiGet('/api/x').catch((e: unknown) => e);
		expect(error).toBeInstanceOf(ApiError);
		expect(error).toMatchObject({ status: 0 });
	});

	it('stops when the request is cancelled while it waits', async () => {
		const fetchMock = scriptFetch(proxy(503), json());
		const controller = new AbortController();
		setWakeHandler(async () => controller.abort());

		await expect(apiGet('/api/x', controller.signal)).rejects.toMatchObject({ name: 'AbortError' });
		expect(fetchMock).toHaveBeenCalledTimes(1);
	});

	it('lets requests that find the API asleep together all wait, and all ask again after', async () => {
		scriptFetch(proxy(503), proxy(503), json(), json());
		let release!: () => void;
		const gate = new Promise<void>((resolve) => (release = resolve));
		const wait = vi.fn(() => gate);
		setWakeHandler(wait);

		const both = Promise.all([apiGet('/api/a'), apiGet('/api/b')]);
		await vi.waitFor(() => expect(wait).toHaveBeenCalledTimes(2));
		release();

		await expect(both).resolves.toEqual([{ ok: true }, { ok: true }]);
	});

	it('without a wake handler (before the app starts it), fails like any unreachable server', async () => {
		scriptFetch(new TypeError('Failed to fetch'));

		await expect(apiGet('/api/x')).rejects.toMatchObject({ status: 0 });
	});
});

describe('a change that finds the API asleep', () => {
	it.each(['POST', 'PUT', 'DELETE'] as const)('is never sent twice (%s): it may have reached the API once it woke', async (method) => {
		const fetchMock = scriptFetch(proxy(504), json());
		const wait = wakeHandler();

		await expect(apiSend(method, '/api/admin/issues/1/github', { title: 'x' })).rejects.toMatchObject({ status: 504 });
		expect(fetchMock).toHaveBeenCalledTimes(1);
		expect(wait).not.toHaveBeenCalled();
	});

	it('reports a network error as an unreachable server', async () => {
		scriptFetch(new TypeError('Failed to fetch'));
		wakeHandler();

		await expect(apiSend('POST', '/api/admin/scans')).rejects.toMatchObject({ status: 0 });
	});
});
