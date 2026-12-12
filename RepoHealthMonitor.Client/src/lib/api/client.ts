import { isWakingResponse } from '#lib/wake.ts';

/** Empty in dev and production alike: the API is reached on the same origin (Vite proxy / Vercel rewrite). */
const BASE = import.meta.env.VITE_API_URL ?? '';

/** Sent on every state-changing request. The API refuses those without it (CSRF protection). */
const CSRF_HEADER = { 'X-Requested-With': 'RepoHealth' };

export class ApiError extends Error {
	/** HTTP status, or 0 when the server could not be reached at all. */
	readonly status: number;

	constructor(status: number, message: string) {
		super(message);
		this.name = 'ApiError';
		this.status = status;
	}
}

/** The first specific reason in a validation problem's "errors" object, e.g. "At least one check must stay enabled." */
function firstValidationMessage(errors: unknown): string | null {
	if (typeof errors !== 'object' || errors === null) return null;
	for (const messages of Object.values(errors)) {
		if (Array.isArray(messages) && typeof messages[0] === 'string' && messages[0]) return messages[0];
	}
	return null;
}

/**
 * The API explains client errors in a ProblemDetails. Use it, but never for 404 or server errors.
 * The one exception is 502: the API sends it on purpose, with a hand-written message, when GitHub refuses
 * something it was asked to do. An unexpected crash is always a plain 500, whose details stay hidden.
 */
async function errorFrom(response: Response): Promise<ApiError> {
	if (response.status === 404) return new ApiError(404, 'Not found');

	if (response.status < 500 || response.status === 502) {
		try {
			const problem = (await response.json()) as { detail?: unknown; title?: unknown; errors?: unknown };
			// A validation problem's title is a generic "One or more validation errors occurred": the real reason is in errors.
			const text =
				firstValidationMessage(problem.errors) ??
				(typeof problem.detail === 'string' ? problem.detail : problem.title);
			if (typeof text === 'string' && text) return new ApiError(response.status, text);
		} catch {
			// No usable body: fall through to the generic message.
		}
	}
	return new ApiError(response.status, `The server responded with an error (${response.status})`);
}

/**
 * Waits until the API is awake, showing the waking screen meanwhile. Set by hooks.client.ts; without one (tests),
 * nothing waits and a sleeping API is reported like any unreachable server.
 */
let waitForServer: (() => Promise<void>) | null = null;

export function setWakeHandler(handler: (() => Promise<void>) | null) {
	waitForServer = handler;
}

/** Once the API is awake again, a read that still gets no answer of its own is given up on: something else is wrong. */
const MAX_WAKE_RETRIES = 2;

async function request<T>(
	method: string,
	path: string,
	options: { body?: unknown; signal?: AbortSignal; fetchFn?: typeof fetch } = {}
): Promise<T> {
	const { body, signal, fetchFn = fetch } = options;
	const headers: Record<string, string> = { Accept: 'application/json' };
	if (method !== 'GET') Object.assign(headers, CSRF_HEADER);
	if (body !== undefined) headers['Content-Type'] = 'application/json';

	for (let attempt = 0; ; attempt++) {
		let response: Response | null = null;
		try {
			response = await fetchFn(`${BASE}${path}`, {
				method,
				headers,
				body: body === undefined ? undefined : JSON.stringify(body),
				signal
			});
		} catch (error) {
			// A cancelled request is not a failure the user should see.
			if (signal?.aborted) throw error;
		}

		const waking = response === null || isWakingResponse(response);
		// The API was asleep (the tab stayed open while nobody used the site): wait for it, then ask again, instead of
		// failing, or a session check would read as signed out. Reads only: a change that got a proxy timeout may still
		// have reached the API once it woke, and sending it again could do it twice.
		if (waking && method === 'GET' && waitForServer && attempt < MAX_WAKE_RETRIES) {
			await waitForServer();
			signal?.throwIfAborted();
			continue;
		}

		if (response === null) throw new ApiError(0, 'Could not reach the server');
		if (!response.ok) throw await errorFrom(response);
		if (response.status === 204) return undefined as T;
		// A holding page from the hosting, not the API.
		if (waking) throw new ApiError(0, 'Could not reach the server');
		return (await response.json()) as T;
	}
}

export const apiGet = <T>(path: string, signal?: AbortSignal, fetchFn?: typeof fetch) =>
	request<T>('GET', path, { signal, fetchFn });

export const apiSend = <T = void>(
	method: 'POST' | 'PUT' | 'PATCH' | 'DELETE',
	path: string,
	body?: unknown,
	signal?: AbortSignal
) => request<T>(method, path, { body, signal });
