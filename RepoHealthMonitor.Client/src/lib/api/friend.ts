import { apiGet, apiSend } from './client';
import type { Session } from './auth';
import type { FriendRepoDetail, FriendReposResponse } from './types';

export const getFriendRepos = (signal?: AbortSignal) =>
	apiGet<FriendReposResponse>('/api/friend/repos', signal);

export const getFriendRepo = (id: number, signal?: AbortSignal) =>
	apiGet<FriendRepoDetail>(`/api/friend/repos/${id}`, signal);

/** Trades a passcode for a friend session (a cookie). Rejects with the API's own explanation on failure. */
export const redeemPasscode = (code: string) => apiSend<Session>('POST', '/api/friend/session', { code });
