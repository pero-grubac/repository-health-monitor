import { redirect } from '@sveltejs/kit';
import { getSession } from '#lib/api/auth.ts';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, url }) => {
	// Already in (a friend, or the admin who can see the same pages): straight through.
	const session = await getSession(fetch).catch(() => null);
	if (session?.role === 'friend' || session?.role === 'admin') redirect(307, '/friends');

	return { expired: url.searchParams.has('expired') };
};
