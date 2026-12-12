import { error, redirect } from '@sveltejs/kit';
import { getSession } from '#lib/api/auth.ts';
import type { LayoutLoad } from './$types';

/**
 * The friend area needs a friend session (the admin may look too). A convenience for the visitor, not the
 * security boundary: the API refuses friend data to anyone else regardless.
 */
export const load: LayoutLoad = async ({ fetch }) => {
	// Only an answer sends anyone to sign in. A sleeping API is waited for (see request in client.ts); if the check still
	// fails, that says nothing about the session, so it is an error page, not the sign-in page.
	const session = await getSession(fetch).catch(() => error(503, 'Could not reach the server'));
	if (session.role !== 'friend' && session.role !== 'admin') redirect(307, '/friends/login');

	return { session };
};
