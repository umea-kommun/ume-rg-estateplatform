import { mount } from '@vue/test-utils';
import { beforeEach, describe, expect, test, vi } from 'vitest';
import { createI18n } from 'vue-i18n';
import BuildingExistingFaultReports from '../BuildingExistingFaultReports.vue';
import type { BuildingWorkOrder } from '@/utils/useBuildingWorkOrders';
import sv from '@/locales/sv.json';

const { trackEvent } = vi.hoisted(() => ({ trackEvent: vi.fn() }));
vi.mock('@/plugins/appInsights', () => ({ appInsights: { trackEvent } }));

const report = (
	title: string,
	place: Partial<BuildingWorkOrder> = {}
): BuildingWorkOrder => ({
	title,
	location: 'Indoor',
	roomId: null,
	roomName: null,
	floorName: null,
	...place,
	displayStatus: 'received',
	reportedAt: '2026-10-10T08:00:00Z',
});

function mountLink(orders: BuildingWorkOrder[]) {
	return mount(BuildingExistingFaultReports, {
		props: { buildingId: 7, orders, source: 'faultReport' },
		global: {
			plugins: [
				createI18n({ legacy: false, locale: 'sv', messages: { sv } }),
			],
			stubs: {
				'v-icon': true,
				'v-alert': { template: '<div><slot /></div>' },
				'v-dialog': {
					props: { modelValue: Boolean },
					template:
						'<div v-if="modelValue" class="dialog"><slot /></div>',
				},
				'v-card': { template: '<div><slot /></div>' },
				'v-card-actions': { template: '<div><slot /></div>' },
				'v-btn': {
					template: '<button v-bind="$attrs"><slot /></button>',
				},
			},
		},
	});
}

describe('BuildingExistingFaultReports', () => {
	beforeEach(() => trackEvent.mockReset());

	test('renders nothing when the building has no public reports', () => {
		expect(mountLink([]).find('.existing-reports').exists()).toBe(false);
	});

	test('uses the singular and plural summary text', () => {
		expect(
			mountLink([report('a')])
				.find('.existing-reports-text')
				.text()
		).toBe('1 pågående felanmälan i byggnaden');
		expect(
			mountLink([report('a'), report('b'), report('c')])
				.find('.existing-reports-text')
				.text()
		).toBe('3 pågående felanmälningar i byggnaden');
	});

	test('opens a modal listing the reports and tracks it', async () => {
		const wrapper = mountLink([
			report('Trasig lampa'),
			report('Läckande kran'),
		]);
		expect(wrapper.find('.dialog').exists()).toBe(false);

		await wrapper.find('.existing-reports-link').trigger('click');

		expect(wrapper.find('h2').text()).toBe('Pågående felanmälningar');
		expect(wrapper.findAll('.report-title').map((e) => e.text())).toEqual([
			'Trasig lampa',
			'Läckande kran',
		]);
		expect(trackEvent).toHaveBeenCalledWith({
			name: 'EstateExistingFaultReportsOpened',
			properties: { buildingId: 7, count: 2, source: 'faultReport' },
		});

		await wrapper.find('.close').trigger('click');

		expect(wrapper.find('.dialog').exists()).toBe(false);
	});

	test('shows the floor and room, or outdoors, under each title', async () => {
		const wrapper = mountLink([
			report('Trasig lampa', {
				roomId: 10,
				roomName: '2.014',
				floorName: '2',
			}),
			report('Läckande kran', { roomId: 11, roomName: '1.002' }),
			report('Trasigt staket', { location: 'Outdoor' }),
			report('Dålig ventilation'),
		]);

		await wrapper.find('.existing-reports-link').trigger('click');

		expect(
			wrapper
				.findAll('.report')
				.map((e) =>
					e.find('.report-place').exists()
						? e.find('.report-place').text()
						: null
				)
		).toEqual(['Våning 2 · Rum 2.014', 'Rum 1.002', 'Utvändigt', null]);
	});
});
