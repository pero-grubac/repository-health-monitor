import { apiGet, apiSend } from './client';

export type Role = 'guest' | 'friend' | 'admin';

/** Who the API thinks this browser is. The session cookie is httpOnly, so the app has to ask. */
export interface Session {
	role: Role;
	name: string | null;
	expiresAt: string | null;
}

/** Never fails for a logged-out visitor: they are simply a guest. Pass a load function's own fetch there. */
export const getSession = (fetchFn?: typeof fetch) =>
	apiGet<Session>('/api/auth/me', undefined, fetchFn);

export const logout = () => apiSend('POST', '/api/auth/logout');

/** Full page load, not a client-side route: the API answers with a redirect to GitHub. */
export const GITHUB_LOGIN_URL = '/api/auth/github/login';
