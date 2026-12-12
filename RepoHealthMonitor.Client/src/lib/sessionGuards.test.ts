import { isHttpError, isRedirect } from '@sveltejs/kit';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { setWakeHandler } from '#lib/api/client.ts';
import { load as adminLoad } from '../routes/admin/(app)/+layout';
import { load as friendLoad } from '../routes/friends/(app)/+layout';

const session = (role: string) => Response.json({ role, name: role === 'guest' ? null : 'x', expiresAt: null });
const asleep = () => new Response('<html>Bad gateway</html>', { status: 503, headers: { 'content-type': 'text/html' } });

/** A load fetch answering each call with the next item; the last one repeats. */
function fetchFrom(...script: (Response | Error)[]) {
	return vi.fn(async () => {
		const next = script.length > 1 ? script.shift()! : script[0];
		if (next instanceof Error) throw next;
		return next.clone();
	}) as unknown as typeof fetch;
}

/** The part of a layout load these tests use: it only needs fetch. */
type GuardLoad = (event: { fetch: typeof fetch }) => unknown;

/** Runs a layout load and returns what it gave back or threw. */
async function run(load: GuardLoad, fetchFn: typeof fetch) {
	try {
		return { data: await load({ fetch: fetchFn }) };
	} catch (thrown) {
		return { thrown };
	}
}

afterEach(() => setWakeHandler(null));

describe.each([
	['admin area', adminLoad as unknown as GuardLoad, 'admin', '/admin/login'],
	['friend area', friendLoad as unknown as GuardLoad, 'friend', '/friends/login']
] as const)('%s', (_name, load, role, loginPath) => {
	it('waits for a sleeping API and lets the signed-in visitor in', async () => {
		const wait = vi.fn(async () => {});
		setWakeHandler(wait);

		const result = await run(load, fetchFrom(asleep(), new TypeError('Failed to fetch'), session(role)));

		expect(wait).toHaveBeenCalledTimes(2);
		expect(result.thrown).toBeUndefined();
		expect(result.data).toMatchObject({ session: { role } });
	});

	it('never sends anyone to sign in when the API cannot be reached: an error page instead', async () => {
		setWakeHandler(async () => {});

		const { thrown } = await run(load, fetchFrom(asleep()));

		expect(isRedirect(thrown)).toBe(false);
		expect(isHttpError(thrown, 503)).toBe(true);
	});

	it('the same without a wake handler', async () => {
		const { thrown } = await run(load, fetchFrom(new TypeError('Failed to fetch')));

		expect(isRedirect(thrown)).toBe(false);
		expect(isHttpError(thrown, 503)).toBe(true);
	});

	it('sends a guest to sign in, once the API says so', async () => {
		setWakeHandler(async () => {});

		const { thrown } = await run(load, fetchFrom(asleep(), session('guest')));

		expect(isRedirect(thrown)).toBe(true);
		expect(thrown).toMatchObject({ location: loginPath });
	});
});
