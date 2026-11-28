import { describe, expect, it, vi } from 'vitest';
import { ApiError } from '#lib/api/client.ts';
import type { ScanRun, ScanStatus } from '#lib/api/types.ts';
import { ScanRunner, type ScanApi } from './scan.svelte';

function run(id: number, status: ScanStatus, scanned = 0, failed = 0, errorMessage: string | null = null): ScanRun {
	return {
		id,
		trigger: 'Manual',
		status,
		startedAt: '2026-06-01T08:00:00Z',
		finishedAt: null,
		seconds: null,
		repositoriesScanned: scanned,
		repositoriesFailed: failed,
		errorMessage,
		averageScore: null,
		averageChange: null
	};
}

/** An API whose get() answers from a script, one entry per poll. */
function fakeApi(script: ScanRun[], overrides: Partial<ScanApi> = {}) {
	let poll = 0;
	const api: ScanApi = {
		start: vi.fn(async () => ({ runId: 7 })),
		get: vi.fn(async (id: number) => ({ run: { ...script[Math.min(poll++, script.length - 1)], id } })),
		latest: vi.fn(async () => null),
		...overrides
	};
	return api;
}

const instant = async () => {};

function runner(api: ScanApi, onFinished = vi.fn(), maxPolls = 400) {
	return { onFinished, scan: new ScanRunner(api, onFinished, { wait: instant, maxPolls }) };
}

const conflict = () => {
	throw new ApiError(409, 'A scan is already running');
};

describe('ScanRunner.start', () => {
	it('starts a scan, follows its progress, and reports the finished run', async () => {
		const api = fakeApi([run(7, 'Running', 0), run(7, 'Running', 10), run(7, 'Completed', 32)]);
		const { scan, onFinished } = runner(api);

		const promise = scan.start();
		expect(scan.status).toBe('running');
		await promise;

		expect(api.start).toHaveBeenCalledTimes(1);
		expect(api.get).toHaveBeenCalledTimes(3);
		expect(scan.status).toBe('idle');
		expect(scan.result?.status).toBe('Completed');
		expect(scan.done).toBe(32);
		expect(scan.error).toBeNull();
		expect(onFinished).toHaveBeenCalledTimes(1);
	});

	it('counts failed repositories as done too, so progress reaches the total', async () => {
		const { scan } = runner(fakeApi([run(7, 'Completed', 30, 2)]));

		await scan.start();

		expect(scan.done).toBe(32);
	});

	it("reports a scan that failed, with the server's reason", async () => {
		const { scan, onFinished } = runner(fakeApi([run(7, 'Failed', 0, 0, 'GitHub is down')]));

		await scan.start();

		expect(scan.error).toBe('GitHub is down');
		expect(scan.status).toBe('idle');
		expect(onFinished).toHaveBeenCalledTimes(1);
	});

	it('uses a generic message when a failed scan has no reason', async () => {
		const { scan } = runner(fakeApi([run(7, 'Failed')]));

		await scan.start();

		expect(scan.error).toBe('The scan failed.');
	});

	it('follows the scan that is already running when the server says 409', async () => {
		const api = fakeApi([run(3, 'Completed', 32)], {
			start: vi.fn(async () => conflict()),
			latest: vi.fn(async () => run(3, 'Running', 5))
		});
		const { scan } = runner(api);

		await scan.start();

		expect(api.get).toHaveBeenCalledWith(3);
		expect(scan.result?.status).toBe('Completed');
		expect(scan.error).toBeNull();
	});

	it('shows the error when the server says 409 but nothing is actually running', async () => {
		const api = fakeApi([], {
			start: vi.fn(async () => conflict()),
			latest: vi.fn(async () => run(3, 'Completed', 32))
		});
		const { scan } = runner(api);

		await scan.start();

		expect(scan.error).toBe('A scan is already running');
	});

	it('shows other start errors as they are, and still returns to idle', async () => {
		const api = fakeApi([], {
			start: vi.fn(async () => {
				throw new ApiError(0, 'Could not reach the server');
			})
		});
		const { scan, onFinished } = runner(api);

		await scan.start();

		expect(scan.error).toBe('Could not reach the server');
		expect(scan.status).toBe('idle');
		expect(onFinished).toHaveBeenCalledTimes(1);
	});

	it('survives losing the connection while following', async () => {
		const api = fakeApi([], {
			get: vi.fn(async () => {
				throw new ApiError(0, 'Could not reach the server');
			})
		});
		const { scan } = runner(api);

		await scan.start();

		expect(scan.error).toBe('Could not reach the server');
		expect(scan.status).toBe('idle');
	});

	it('gives up following after too many polls, without claiming the scan failed', async () => {
		const api = fakeApi([run(7, 'Running', 1)]);
		const { scan } = runner(api, vi.fn(), 5);

		await scan.start();

		expect(api.get).toHaveBeenCalledTimes(5);
		expect(scan.error).toContain('unusually long');
		expect(scan.status).toBe('idle');
	});

	it('ignores a second start while one is running, and reports back only once', async () => {
		const api = fakeApi([run(7, 'Running', 1), run(7, 'Completed', 32)]);
		const { scan, onFinished } = runner(api);

		await Promise.all([scan.start(), scan.start()]);

		expect(api.start).toHaveBeenCalledTimes(1);
		expect(onFinished).toHaveBeenCalledTimes(1);
	});

	it('clears the previous outcome when a new scan starts', async () => {
		const { scan } = runner(fakeApi([run(7, 'Failed', 0, 0, 'boom'), run(7, 'Completed', 32)]));

		await scan.start();
		expect(scan.error).toBe('boom');
		await scan.start();

		expect(scan.error).toBeNull();
		expect(scan.result?.status).toBe('Completed');
	});

	it('waits between polls', async () => {
		const wait = vi.fn(async () => {});
		const api = fakeApi([run(7, 'Running'), run(7, 'Running'), run(7, 'Completed')]);
		const scan = new ScanRunner(api, vi.fn(), { wait, pollMs: 1500 });

		await scan.start();

		expect(wait).toHaveBeenCalledTimes(2);
		expect(wait).toHaveBeenCalledWith(1500);
	});
});

describe('ScanRunner.attach', () => {
	it('follows a scan started elsewhere without starting another', async () => {
		const api = fakeApi([run(9, 'Running', 4), run(9, 'Completed', 32)]);
		const { scan, onFinished } = runner(api);

		await scan.attach(9);

		expect(api.start).not.toHaveBeenCalled();
		expect(api.get).toHaveBeenCalledWith(9);
		expect(scan.result?.status).toBe('Completed');
		expect(onFinished).toHaveBeenCalledTimes(1);
	});
});
