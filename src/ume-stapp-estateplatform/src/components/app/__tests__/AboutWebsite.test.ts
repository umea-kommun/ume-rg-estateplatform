import { mount, RouterLinkStub } from '@vue/test-utils';
import { describe, expect, test } from 'vitest';
import { createI18n } from 'vue-i18n';
import sv from '@/locales/sv.json';
import { EstateRoutes } from '@/router/routes';
import AboutWebsite from '../AboutWebsite.vue';

describe('AboutWebsite', () => {
	test('links to the cookie page', () => {
		const wrapper = mount(AboutWebsite, {
			global: {
				plugins: [
					createI18n({
						legacy: false,
						locale: 'sv',
						messages: { sv },
					}),
				],
				stubs: {
					AppContent: { template: '<div><slot /></div>' },
					'router-link': RouterLinkStub,
				},
			},
		});
		const link = wrapper
			.findAllComponents(RouterLinkStub)
			.find((a) => a.text() === 'Kakor (cookies)');

		expect(link?.props('to')).toEqual({ name: EstateRoutes.CookieInfo });
	});
});
