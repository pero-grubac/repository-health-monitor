import { apiGet } from './client';
import type { PublicRepoDetail, PublicReposResponse } from './types';

export const getPublicRepos = (signal?: AbortSignal) =>
	apiGet<PublicReposResponse>('/api/public/repos', signal);

export const getPublicRepo = (id: number, signal?: AbortSignal) =>
	apiGet<PublicRepoDetail>(`/api/public/repos/${id}`, signal);
