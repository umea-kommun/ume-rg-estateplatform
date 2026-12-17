import { onBeforeUnmount, ref, watch, type Ref } from 'vue';
import Config from '@/Config';
import store from '@/store/store';
import { createHttpClient } from '@/utils/httpClient';
import { useFeatureFlags } from '@/utils/useFeatureFlags';
import type { WorkOrderDisplayStatus } from '@/utils/useWorkOrders';

/** Mirrors BuildingWorkOrderModel: an open fault report anyone may see, with a neutral title. */
export interface BuildingWorkOrder {
	title: string;
	location: 'Indoor' | 'Outdoor' | null;
	roomId: number | null;
	roomName: string | null;
	floorName: string | null;
	displayStatus: WorkOrderDisplayStatus | null;
	reportedAt: string;
}

const httpClient = createHttpClient({ baseURL: Config.VUE_APP_ESTATE_SERVICE });

/**
 * Lists the saved public fault reports on a building, then replaces them with the
 * refreshed list. The section is optional, so any failure just leaves it empty.
 */
export function useBuildingWorkOrders(
	buildingId: Readonly<Ref<number | null>>
) {
	const { isEnabled } = useFeatureFlags();
	const orders = ref<BuildingWorkOrder[]>([]);
	let controller = new AbortController();

	async function load(id: number) {
		const { signal } = controller;
		const config = {
			headers: { Authorization: 'Bearer ' + store.state.user.token },
			signal,
		};
		const url = `/workorders/buildings/${id}`;

		try {
			const { data } = await httpClient.get<BuildingWorkOrder[]>(
				url,
				config
			);
			if (signal.aborted) return;
			orders.value = data;
			if (!data.length) return;

			const refreshed = await httpClient.post<BuildingWorkOrder[]>(
				`${url}/sync`,
				null,
				config
			);
			if (!signal.aborted) orders.value = refreshed.data;
		} catch {
			// Keeps whatever was loaded: the saved list is still useful without the refresh.
		}
	}

	// Signed-in rather than the token itself, so a silent token renewal does not reload the list.
	watch(
		[
			buildingId,
			() => !!store.state.user.token,
			() => isEnabled('BuildingWorkOrders'),
		],
		([id, signedIn, enabled]) => {
			controller.abort();
			controller = new AbortController();
			orders.value = [];
			if (id && signedIn && enabled) void load(id);
		},
		{ immediate: true }
	);
	onBeforeUnmount(() => controller.abort());

	return { orders };
}
