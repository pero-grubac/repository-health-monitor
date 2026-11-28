import type { HealthStatus, PublicRepo, ScorePoint } from '#lib/api/types.ts';

export type StatusFilter = 'All' | HealthStatus;

/** Case-insensitive match on name, description and language, combined with the status filter. */
export function filterRepos<T extends PublicRepo>(repos: T[], query: string, status: StatusFilter): T[] {
	const needle = query.trim().toLowerCase();

	return repos.filter((repo) => {
		if (status !== 'All' && repo.status !== status) return false;
		if (!needle) return true;
		return [repo.name, repo.description, repo.language].some((field) =>
			field?.toLowerCase().includes(needle)
		);
	});
}

export function countByStatus(repos: PublicRepo[]): Record<StatusFilter, number> {
	const counts: Record<StatusFilter, number> = { All: repos.length, Passing: 0, Warning: 0, Critical: 0 };
	for (const repo of repos) {
		if (repo.status) counts[repo.status]++;
	}
	return counts;
}

/** Score change between the last two scans, or null when there is nothing to compare. */
export function scoreChange(history: ScorePoint[]): number | null {
	if (history.length < 2) return null;
	return history[history.length - 1].score - history[history.length - 2].score;
}
