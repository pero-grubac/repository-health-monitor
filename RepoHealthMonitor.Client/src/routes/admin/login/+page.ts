import { redirect } from '@sveltejs/kit';
import { getSession } from '#lib/api/auth.ts';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, url }) => {
	// Already signed in: nothing to do here.
	const session = await getSession(fetch).catch(() => null);
	if (session?.role === 'admin') redirect(307, '/admin');

	return { error: url.searchParams.get('error') };
};
