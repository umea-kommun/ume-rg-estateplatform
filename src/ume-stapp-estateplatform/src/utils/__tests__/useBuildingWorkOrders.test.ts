import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { defineComponent, ref } from 'vue';
import store from '@/store/store';
import { useBuildingWorkOrders } from '../useBuildingWorkOrders';

const { get, post, flags } = vi.hoisted(() => ({
	get: vi.fn(),
	post: vi.fn(),
	flags: { enabled: true },
}));
vi.mock('@/utils/httpClient', () => ({
	createHttpClient: () => ({ get, post }),
}));
vi.mock('@/Config', () => ({ default: { VUE_APP_ESTATE_SERVICE: '/api' } }));
vi.mock('@/store/store', async () => {
	const { reactive } = await import('vue');
	return { default: reactive({ state: { user: { token: 'token' } } }) };
});
vi.mock('@/utils/useFeatureFlags', () => ({
	useFeatureFlags: () => ({ isEnabled: () => flags.enabled }),
}));

const saved = {
	title: 'Trasig lampa',
	location: 'Indoor',
	roomId: 10,
	roomName: '2.014',
	floorName: '2',
	displayStatus: 'received',
	reportedAt: '2026-10-10T08:00:00Z',
};

function setup(buildingId = 1) {
	const id = ref<number | null>(buildingId);
	let result!: ReturnType<typeof useBuildingWorkOrders>;
	mount(
		defineComponent({
			setup() {
				result = useBuildingWorkOrders(id);
				return () => null;
			},
		})
	);
	return { id, result };
}

describe('building work orders', () => {
	enableAutoUnmount(afterEach);

	beforeEach(() => {
		get.mockReset();
		post.mockReset();
		flags.enabled = true;
		store.state.user.token = 'token';
		get.mockResolvedValue({ data: [saved] });
	});

	test('shows the saved list, then the refreshed one', async () => {
		post.mockResolvedValue({ data: [] });
		const { result } = setup();

		expect(get).toHaveBeenCalledWith(
			'/workorders/buildings/1',
			expect.anything()
		);
		await flushPromises();

		expect(post).toHaveBeenCalledWith(
			'/workorders/buildings/1/sync',
			null,
			expect.anything()
		);
		expect(result.orders.value).toEqual([]);
	});

	test('keeps the saved list when the refresh fails', async () => {
		post.mockRejectedValue(new Error('timeout'));
		const { result } = setup();
		await flushPromises();

		expect(result.orders.value).toEqual([saved]);
	});

	test('skips the refresh when nothing is listed', async () => {
		get.mockResolvedValue({ data: [] });
		setup();
		await flushPromises();

		expect(post).not.toHaveBeenCalled();
	});

	test('stays empty and quiet when the list cannot be loaded', async () => {
		get.mockRejectedValue(new Error('404'));
		const { result } = setup();
		await flushPromises();

		expect(result.orders.value).toEqual([]);
	});

	test('does not call the API when the feature is off', () => {
		flags.enabled = false;
		setup();

		expect(get).not.toHaveBeenCalled();
	});

	test('keeps the list when the token is renewed', async () => {
		post.mockResolvedValue({ data: [saved] });
		const { result } = setup();
		await flushPromises();

		store.state.user.token = 'renewed';
		await flushPromises();

		expect(get).toHaveBeenCalledTimes(1);
		expect(result.orders.value).toEqual([saved]);
	});

	test('reloads for a new building', async () => {
		post.mockResolvedValue({ data: [saved] });
		const { id } = setup();
		await flushPromises();

		id.value = 2;
		await flushPromises();

		expect(get).toHaveBeenLastCalledWith(
			'/workorders/buildings/2',
			expect.anything()
		);
	});
});
