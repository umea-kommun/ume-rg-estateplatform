import { mount } from '@vue/test-utils';
import { describe, expect, test, vi } from 'vitest';
import { nextTick } from 'vue';
import { TCookieInfo } from '@turkos/cookie-consent';
import i18n from '@/plugins/i18next';
import { createEstateCookieConsent } from '@/plugins/cookieConsent';

vi.mock('@/utils/Config', () => ({ default: {} }));
vi.mock('@/Config', () => ({ default: { VUE_APP_I18N_LOCALE: 'sv' } }));

describe('Fastighetsportalen cookie items', () => {
	test('has Swedish and English texts for every item', () => {
		for (const item of createEstateCookieConsent().items.value) {
			for (const text of [item.purpose, item.duration]) {
				expect(text, item.name).toMatchObject({
					sv: expect.any(String),
					en: expect.any(String),
				});
			}
		}
	});

	test('switches the items to English when the user changes language', async () => {
		const wrapper = mount(TCookieInfo, {
			global: { plugins: [createEstateCookieConsent()] },
		});
		expect(wrapper.text()).toContain(
			'Kommer ihåg vilka driftmeddelanden du har stängt.'
		);

		i18n.global.locale = 'en';
		await nextTick();

		expect(wrapper.text()).toContain(
			'Remembers which service messages you have closed.'
		);
		expect(wrapper.text()).toContain('Until you clear your browser');
		i18n.global.locale = 'sv';
	});
});
