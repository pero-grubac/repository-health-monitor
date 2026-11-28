import { redirect } from '@sveltejs/kit';
import { getSession } from '#lib/api/auth.ts';
import type { LayoutLoad } from './$types';

/**
 * Everything under /admin except the sign-in page needs an admin session. This is a convenience for the
 * user, not the security boundary: the API refuses admin requests from anyone else regardless.
 */
export const load: LayoutLoad = async ({ fetch }) => {
	const session = await getSession(fetch).catch(() => null);
	if (session?.role !== 'admin') redirect(307, '/admin/login');

	return { session };
};
