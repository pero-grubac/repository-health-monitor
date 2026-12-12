import { error, redirect } from '@sveltejs/kit';
import { getSession } from '#lib/api/auth.ts';
import type { LayoutLoad } from './$types';

/**
 * Everything under /admin except the sign-in page needs an admin session. This is a convenience for the
 * user, not the security boundary: the API refuses admin requests from anyone else regardless.
 */
export const load: LayoutLoad = async ({ fetch }) => {
	// Only an answer sends anyone to sign in. A sleeping API is waited for (see request in client.ts); if the check still
	// fails, that says nothing about the session, so it is an error page, not the sign-in page.
	const session = await getSession(fetch).catch(() => error(503, 'Could not reach the server'));
	if (session.role !== 'admin') redirect(307, '/admin/login');

	return { session };
};
