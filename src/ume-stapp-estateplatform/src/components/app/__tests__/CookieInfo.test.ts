import { mount } from '@vue/test-utils';
import { describe, expect, test } from 'vitest';
import { createI18n } from 'vue-i18n';
import { createCookieConsent } from '@turkos/cookie-consent';
import sv from '@/locales/sv.json';
import CookieInfo from '../CookieInfo.vue';

describe('CookieInfo', () => {
	test('shows the cookie information with the page heading', () => {
		const cookieConsent = createCookieConsent({
			version: 1,
			items: [
				{
					name: 'OauthState',
					type: 'localStorage',
					category: 'necessary',
					purpose: 'Inloggning',
					duration: 'Tills du rensar webbläsaren',
				},
			],
		});
		const wrapper = mount(CookieInfo, {
			global: {
				plugins: [
					createI18n({
						legacy: false,
						locale: 'sv',
						messages: { sv },
					}),
					cookieConsent,
				],
				stubs: {
					AppContent: { template: '<div><slot /></div>' },
				},
			},
		});

		expect(wrapper.find('h1').text()).toBe('Kakor (cookies)');
		expect(wrapper.text()).toContain('OauthState');
	});
});
