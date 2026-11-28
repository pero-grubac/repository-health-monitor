import { ApiError } from '#lib/api/client.ts';
import type { ScanRun, StartedScan } from '#lib/api/types.ts';

/** What the runner needs from the API. Injected so it can be tested without a server. */
export interface ScanApi {
	start(): Promise<StartedScan>;
	get(id: number): Promise<{ run: ScanRun }>;
	/** The most recent run, or null when there has never been one. */
	latest(): Promise<ScanRun | null>;
}

interface Options {
	pollMs?: number;
	/** Gives up following after this many polls (the scan itself carries on regardless). */
	maxPolls?: number;
	wait?: (ms: number) => Promise<void>;
}

/**
 * Starts a scan, or picks up one that is already running, and follows it until it ends.
 * Whatever happens, it returns to idle and reports back once, so the page can refresh its data.
 */
export class ScanRunner {
	status = $state<'idle' | 'running'>('idle');
	/** Repositories finished so far in the run being followed. */
	done = $state(0);
	/** How the last run ended, kept until the next one starts. */
	result = $state<ScanRun | null>(null);
	error = $state<string | null>(null);

	private readonly pollMs: number;
	private readonly maxPolls: number;
	private readonly wait: (ms: number) => Promise<void>;

	constructor(
		private readonly api: ScanApi,
		private readonly onFinished: () => void,
		options: Options = {}
	) {
		this.pollMs = options.pollMs ?? 1500;
		this.maxPolls = options.maxPolls ?? 400;
		this.wait = options.wait ?? ((ms) => new Promise((resolve) => setTimeout(resolve, ms)));
	}

	get running(): boolean {
		return this.status === 'running';
	}

	/** Start a new scan. If one is already running (a 409), follow that one instead. */
	start(): Promise<void> {
		return this.track(async () => {
			try {
				return (await this.api.start()).runId;
			} catch (error) {
				if (error instanceof ApiError && error.status === 409) {
					const latest = await this.api.latest();
					if (latest?.status === 'Running') return latest.id;
				}
				throw error;
			}
		});
	}

	/** Follow a scan that was started elsewhere, for example by the weekly schedule. */
	attach(runId: number): Promise<void> {
		return this.track(async () => runId);
	}

	private async track(getRunId: () => Promise<number>): Promise<void> {
		if (this.running) return;

		this.status = 'running';
		this.error = null;
		this.result = null;
		this.done = 0;

		try {
			await this.follow(await getRunId());
		} catch (error) {
			this.error = error instanceof Error ? error.message : 'The scan could not be followed.';
		} finally {
			this.status = 'idle';
			this.onFinished();
		}
	}

	private async follow(runId: number): Promise<void> {
		for (let poll = 0; poll < this.maxPolls; poll++) {
			const { run } = await this.api.get(runId);
			this.done = run.repositoriesScanned + run.repositoriesFailed;

			if (run.status !== 'Running') {
				this.result = run;
				if (run.status === 'Failed') this.error = run.errorMessage ?? 'The scan failed.';
				return;
			}
			await this.wait(this.pollMs);
		}
		throw new Error('The scan is taking unusually long. It keeps running; check the scan history later.');
	}
}
