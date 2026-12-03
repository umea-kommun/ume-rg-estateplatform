import { mount } from '@vue/test-utils';
import { describe, expect, test, vi } from 'vitest';
import { createI18n } from 'vue-i18n';
import { createCookieConsent } from '@turkos/cookie-consent';
import sv from '@/locales/sv.json';
import AppFooter from '../AppFooter.vue';

vi.mock('@/utils/Config', () => ({
	default: {
		VUE_APP_UMEA_SE_URL: 'https://www.umea.se/',
		VUE_APP_ERROR_REPORT_URL: 'https://e.umea.se/felanmalan',
		VUE_APP_AVAILABILITY_STATEMENT_URL: 'https://e.umea.se/tillganglighet',
	},
}));

describe('AppFooter', () => {
	test('opens the cookie settings after the accessibility statement', async () => {
		const cookieConsent = createCookieConsent({ version: 1 });
		const wrapper = mount(AppFooter, {
			global: {
				plugins: [
					createI18n({
						legacy: false,
						locale: 'sv',
						messages: { sv },
					}),
					cookieConsent,
				],
			},
		});
		const links = wrapper.findAll(
			'.footer-links > a, .footer-links > button'
		);
		const button = wrapper.find('button.footer-link-button');

		expect(links.map((link) => link.text())).toEqual([
			'Startsida',
			'Umea.se',
			'Rapportera fel i Fastighetsportalen',
			'Tillgänglighetsredogörelse',
			'Cookieinställningar',
			'Om webbplatsen',
		]);
		await button.trigger('click');
		expect(cookieConsent.state.settingsOpen).toBe(true);
	});
});
