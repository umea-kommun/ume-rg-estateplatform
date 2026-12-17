import { mount } from '@vue/test-utils';
import { beforeEach, describe, expect, test, vi } from 'vitest';
import { createI18n } from 'vue-i18n';
import ExistingFaultReportMatches from '../ExistingFaultReportMatches.vue';
import type { BuildingWorkOrder } from '@/utils/useBuildingWorkOrders';
import sv from '@/locales/sv.json';

const { trackEvent } = vi.hoisted(() => ({ trackEvent: vi.fn() }));
vi.mock('@/plugins/appInsights', () => ({ appInsights: { trackEvent } }));

const report = (
	title: string,
	place: Partial<BuildingWorkOrder>
): BuildingWorkOrder => ({
	title,
	location: 'Indoor',
	roomId: null,
	roomName: null,
	floorName: null,
	displayStatus: 'received',
	reportedAt: '2026-10-10T08:00:00Z',
	...place,
});

const orders = [
	report('Trasig lampa', { roomId: 10, roomName: '2.014' }),
	report('Läckande kran', { roomId: 11, roomName: '1.002' }),
	report('Trasigt staket', { location: 'Outdoor' }),
	report('Dålig ventilation', {}),
];

function mountMatches(roomId: number | null, outdoor = false) {
	return mount(ExistingFaultReportMatches, {
		props: { buildingId: 7, orders, roomId, outdoor },
		global: {
			plugins: [
				createI18n({ legacy: false, locale: 'sv', messages: { sv } }),
			],
			stubs: {
				'v-icon': true,
				'v-alert': { template: '<section><slot /></section>' },
			},
		},
	});
}

const titles = (wrapper: ReturnType<typeof mountMatches>) =>
	wrapper.findAll('.report-title').map((e) => e.text());

describe('ExistingFaultReportMatches', () => {
	beforeEach(() => trackEvent.mockReset());

	test('lists only the reports in the selected room', () => {
		const wrapper = mountMatches(10);

		expect(wrapper.find('h3').text()).toBe('Redan anmält här');
		expect(titles(wrapper)).toEqual(['Trasig lampa']);
		expect(trackEvent).toHaveBeenCalledWith({
			name: 'EstateExistingFaultReportMatchesShown',
			properties: { buildingId: 7, roomId: 10, outdoor: false, count: 1 },
		});
	});

	test('lists the outdoor reports for an outdoor fault', () => {
		const wrapper = mountMatches(null, true);

		expect(wrapper.find('h3').text()).toBe('Redan anmält utvändigt');
		expect(titles(wrapper)).toEqual(['Trasigt staket']);
	});

	test('renders nothing before a room is picked or when nothing matches', () => {
		expect(mountMatches(null).find('.matches').exists()).toBe(false);
		expect(mountMatches(99).find('.matches').exists()).toBe(false);
		expect(trackEvent).not.toHaveBeenCalled();
	});

	test('tracks again when another matching room is picked', async () => {
		const wrapper = mountMatches(10);
		await wrapper.setProps({ roomId: 11 });

		expect(titles(wrapper)).toEqual(['Läckande kran']);
		expect(trackEvent).toHaveBeenCalledTimes(2);
	});
});
