import { afterEach, describe, expect, it, vi } from 'vitest';
import { shouldRetry } from '#lib/query.ts';
import { ApiError, apiGet, apiSend } from './client';

function mockFetch(impl: () => Promise<Response>) {
	const fn = vi.fn(impl);
	vi.stubGlobal('fetch', fn);
	return fn;
}

/** The RequestInit of the first call, which the narrowly typed mock does not expose. */
function firstInit(fn: ReturnType<typeof mockFetch>): RequestInit {
	return (fn.mock.calls as unknown as [string, RequestInit][])[0][1];
}

afterEach(() => vi.unstubAllGlobals());

describe('apiGet', () => {
	it('returns the parsed body on success and asks for JSON', async () => {
		const fetchMock = mockFetch(async () => Response.json({ ok: true }));

		await expect(apiGet<{ ok: boolean }>('/api/x')).resolves.toEqual({ ok: true });
		expect(fetchMock).toHaveBeenCalledWith('/api/x', expect.objectContaining({
			headers: { Accept: 'application/json' }
		}));
	});

	it('turns a 404 into a friendly ApiError', async () => {
		mockFetch(async () => new Response(null, { status: 404 }));

		await expect(apiGet('/api/x')).rejects.toMatchObject({ name: 'ApiError', status: 404, message: 'Not found' });
	});

	it('turns other failures into an ApiError with the status', async () => {
		mockFetch(async () => new Response(null, { status: 500 }));

		await expect(apiGet('/api/x')).rejects.toMatchObject({ status: 500 });
	});

	it('reports an unreachable server as status 0', async () => {
		mockFetch(async () => {
			throw new TypeError('Failed to fetch');
		});

		const error = (await apiGet('/api/x').catch((e: unknown) => e)) as ApiError;
		expect(error).toBeInstanceOf(ApiError);
		expect(error.status).toBe(0);
	});

	it('lets a cancelled request through untouched instead of reporting an error', async () => {
		const controller = new AbortController();
		controller.abort();
		mockFetch(async () => {
			throw new DOMException('Aborted', 'AbortError');
		});

		const error = (await apiGet('/api/x', controller.signal).catch((e: unknown) => e)) as Error;
		expect(error).not.toBeInstanceOf(ApiError);
		expect(error.name).toBe('AbortError');
	});
});

describe('shouldRetry', () => {
	it('never retries a definite client error like 404', () => {
		expect(shouldRetry(0, new ApiError(404, 'Not found'))).toBe(false);
	});

	it('retries network and server failures, but only twice', () => {
		expect(shouldRetry(0, new ApiError(0, 'down'))).toBe(true);
		expect(shouldRetry(1, new ApiError(503, 'busy'))).toBe(true);
		expect(shouldRetry(2, new ApiError(503, 'busy'))).toBe(false);
	});
});

describe('apiSend', () => {
	it('always sends the CSRF header, and JSON when there is a body', async () => {
		const fetchMock = mockFetch(async () => Response.json({ id: 1 }));

		await apiSend('POST', '/api/x', { label: 'Anna' });

		expect(fetchMock).toHaveBeenCalledWith(
			'/api/x',
			expect.objectContaining({
				method: 'POST',
				body: '{"label":"Anna"}',
				headers: expect.objectContaining({
					'X-Requested-With': 'RepoHealth',
					'Content-Type': 'application/json'
				})
			})
		);
	});

	it('sends no body and no content type when there is none', async () => {
		const fetchMock = mockFetch(async () => new Response(null, { status: 204 }));

		await apiSend('DELETE', '/api/x/1');

		const init = firstInit(fetchMock);
		expect(init.body).toBeUndefined();
		expect(init.headers).not.toHaveProperty('Content-Type');
		expect(init.headers).toHaveProperty('X-Requested-With');
	});

	it('returns nothing for 204 No Content instead of failing to parse', async () => {
		mockFetch(async () => new Response(null, { status: 204 }));

		await expect(apiSend('POST', '/api/auth/logout')).resolves.toBeUndefined();
	});

	it('never sends the CSRF header on plain reads', async () => {
		const fetchMock = mockFetch(async () => Response.json({}));

		await apiGet('/api/x');

		expect(firstInit(fetchMock).headers).not.toHaveProperty('X-Requested-With');
	});
});

describe('error messages', () => {
	const problem = (status: number, body: object) => Response.json(body, { status });

	it('uses the API explanation for a client error', async () => {
		mockFetch(async () => problem(401, { title: 'Invalid passcode', detail: 'That passcode is not valid.' }));

		await expect(apiSend('POST', '/api/x', {})).rejects.toMatchObject({
			status: 401,
			message: 'That passcode is not valid.'
		});
	});

	it('falls back to the title when there is no detail', async () => {
		mockFetch(async () => problem(429, { title: 'Too many attempts' }));

		await expect(apiSend('POST', '/api/x', {})).rejects.toMatchObject({ message: 'Too many attempts' });
	});

	it('never shows server error details to the user', async () => {
		mockFetch(async () => problem(500, { detail: 'NullReferenceException at Foo.Bar' }));

		const error = (await apiGet('/api/x').catch((e: unknown) => e)) as ApiError;
		expect(error.message).toBe('The server responded with an error (500)');
	});

	it('shows the explanation when GitHub refused something, which the API sends as a 502', async () => {
		mockFetch(async () => problem(502, { title: 'GitHub could not create the issue', detail: 'GitHub would not let the token in. Nothing was saved.' }));

		await expect(apiSend('POST', '/api/x', {})).rejects.toMatchObject({
			status: 502,
			message: 'GitHub would not let the token in. Nothing was saved.'
		});
	});

	it('still hides the details of every other server error', async () => {
		for (const status of [500, 501, 503, 504]) {
			mockFetch(async () => problem(status, { detail: 'stack trace here' }));

			const error = (await apiGet('/api/x').catch((e: unknown) => e)) as ApiError;
			expect(error.message).toBe(`The server responded with an error (${status})`);
		}
	});

	it('prefers the specific reason in a validation problem over its generic title', async () => {
		mockFetch(async () =>
			problem(400, {
				title: 'One or more validation errors occurred.',
				errors: { Checks: ['At least one check must stay enabled.', 'Another problem'] }
			})
		);

		await expect(apiSend('PUT', '/api/x', {})).rejects.toMatchObject({
			status: 400,
			message: 'At least one check must stay enabled.'
		});
	});

	it('uses the first field that has a message, and ignores empty ones', async () => {
		mockFetch(async () => problem(400, { title: 'Invalid', errors: { A: [], B: ['B is wrong'] } }));

		await expect(apiSend('PUT', '/api/x', {})).rejects.toMatchObject({ message: 'B is wrong' });
	});

	it('falls back to the title when the errors object has nothing usable', async () => {
		mockFetch(async () => problem(400, { title: 'Invalid request', errors: {} }));

		await expect(apiSend('PUT', '/api/x', {})).rejects.toMatchObject({ message: 'Invalid request' });
	});

	it('keeps 404 friendly whatever the body says', async () => {
		mockFetch(async () => problem(404, { detail: 'Repository 12 does not exist in table Repositories' }));

		await expect(apiGet('/api/x')).rejects.toMatchObject({ message: 'Not found' });
	});

	it('copes with a client error that has no usable body', async () => {
		mockFetch(async () => new Response('not json', { status: 400 }));

		await expect(apiGet('/api/x')).rejects.toMatchObject({
			status: 400,
			message: 'The server responded with an error (400)'
		});
	});
});
