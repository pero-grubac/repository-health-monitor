import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { WakeOptions } from './wake';

// No DOM here: record what would be mounted, and drive the waker by hand.
const mounted: unknown[] = [];
vi.mock('svelte', async (original) => ({
	...(await original<typeof import('svelte')>()),
	mount: vi.fn((_component: unknown, options: { props: unknown }) => {
		mounted.push(options.props);
		return options.props;
	}),
	unmount: vi.fn(async (screen: unknown) => {
		mounted.splice(mounted.indexOf(screen), 1);
	})
}));

let wakers: { options: WakeOptions; wake: () => void; retry: ReturnType<typeof vi.fn> }[] = [];
vi.mock('#lib/wake.ts', () => ({
	wakeServer: (options: WakeOptions) => {
		let wake!: () => void;
		const ready = new Promise<void>((resolve) => (wake = resolve));
		const waker = { options, wake, retry: vi.fn() };
		wakers.push(waker);
		return { ready, retry: waker.retry };
	}
}));

const { waitForServer } = await import('./wakeScreen.svelte');

beforeEach(() => {
	wakers = [];
	mounted.length = 0;
	vi.stubGlobal('document', { body: {} });
});
afterEach(() => {
	vi.clearAllMocks();
	vi.unstubAllGlobals();
});

describe('waitForServer', () => {
	it('mounts nothing while the API might still answer quickly', async () => {
		const waiting = waitForServer();
		wakers[0].options.onPhase?.('ready');
		wakers[0].wake();
		await waiting;

		expect(mounted).toEqual([]);
	});

	it('shows the screen once waking, switches to slow, and removes it when the API is up', async () => {
		const waiting = waitForServer();
		const { options, wake } = wakers[0];

		options.onPhase?.('waking');
		expect(mounted).toEqual([expect.objectContaining({ slow: false })]);
		options.onPhase?.('slow');
		expect(mounted).toEqual([expect.objectContaining({ slow: true })]);

		wake();
		await waiting;
		expect(mounted).toEqual([]);
	});

	it('wires Retry to the waker', async () => {
		const waiting = waitForServer();
		wakers[0].options.onPhase?.('slow');
		(mounted[0] as { onretry: () => void }).onretry();

		expect(wakers[0].retry).toHaveBeenCalledTimes(1);
		wakers[0].wake();
		await waiting;
	});

	it('shares one wait, one screen and one set of requests between everything that finds the API asleep', async () => {
		const first = waitForServer();
		const second = waitForServer();
		wakers[0].options.onPhase?.('waking');

		expect(wakers).toHaveLength(1);
		expect(mounted).toHaveLength(1);

		wakers[0].wake();
		await Promise.all([first, second]);
	});

	it('starts a fresh wait once the last one is over, for the next time the API falls asleep', async () => {
		const first = waitForServer();
		wakers[0].wake();
		await first;

		const second = waitForServer();
		expect(wakers).toHaveLength(2);
		wakers[1].wake();
		await second;
	});
});
