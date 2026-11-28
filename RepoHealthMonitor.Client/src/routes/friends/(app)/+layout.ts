import { redirect } from '@sveltejs/kit';
import { getSession } from '#lib/api/auth.ts';
import type { LayoutLoad } from './$types';

/**
 * The friend area needs a friend session (the admin may look too). A convenience for the visitor, not the
 * security boundary: the API refuses friend data to anyone else regardless.
 */
export const load: LayoutLoad = async ({ fetch }) => {
	const session = await getSession(fetch).catch(() => null);
	if (session?.role !== 'friend' && session?.role !== 'admin') redirect(307, '/friends/login');

	return { session };
};
