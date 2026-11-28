import { QueryClient } from '@tanstack/svelte-query';
import { ApiError } from '#lib/api/client.ts';

/** Retry flaky failures (network, 5xx) twice, but never a definite answer like 404. */
export function shouldRetry(failureCount: number, error: unknown): boolean {
	if (error instanceof ApiError && error.status >= 400 && error.status < 500) return false;
	return failureCount < 2;
}

export const queryClient = new QueryClient({
	defaultOptions: {
		queries: {
			// The API caches for 5 minutes and data changes weekly, so refetching sooner is pointless.
			staleTime: 5 * 60 * 1000,
			refetchOnWindowFocus: false,
			retry: shouldRetry
		}
	}
});
