import { mount } from '@vue/test-utils';
import { describe, expect, test } from 'vitest';
import { createI18n } from 'vue-i18n';
import RoomCard from '../RoomCard.vue';
import { IBuildingRoom } from '@/models/Interfaces';
import sv from '@/locales/sv.json';

const room = {
	id: 10,
	name: '2.014',
	floorName: '2',
	grossArea: 12,
} as IBuildingRoom;

const mountCard = (faultReportCount?: number) =>
	mount(RoomCard, {
		props: { room, faultReportCount },
		global: {
			plugins: [
				createI18n({ legacy: false, locale: 'sv', messages: { sv } }),
			],
			stubs: {
				'v-list-item': { template: '<div><slot /></div>' },
				'v-icon': true,
				'favorite-button': true,
			},
		},
	});

describe('RoomCard', () => {
	test('shows how many ongoing fault reports the room has', () => {
		expect(mountCard(1).find('.fault-reports').text()).toBe(
			'1 pågående felanmälan'
		);
		expect(mountCard(3).find('.fault-reports').text()).toBe(
			'3 pågående felanmälningar'
		);
	});

	test('shows nothing when the room has no fault reports', () => {
		expect(mountCard().find('.fault-reports').exists()).toBe(false);
		expect(mountCard(0).find('.fault-reports').exists()).toBe(false);
	});
});
