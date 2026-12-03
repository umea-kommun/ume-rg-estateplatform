import { unref } from 'vue';
import { createCookieConsent, type CookieItem } from '@turkos/cookie-consent';
import i18n from '@/plugins/i18next';
import Config from '@/utils/Config';

const untilCleared = {
	sv: 'Tills du rensar webbläsaren',
	en: 'Until you clear your browser',
};
const untilTabClosed = {
	sv: 'Tills du stänger fliken',
	en: 'Until you close the tab',
};

/** What Fastighetsportalen itself stores in the browser. App Insights adds its own items. */
const items: CookieItem[] = [
	{
		name: 'turkosCookieConsent',
		type: 'localStorage',
		category: 'necessary',
		purpose: {
			sv: 'Sparar ditt val om kakor.',
			en: 'Saves your choice about cookies.',
		},
		duration: untilCleared,
	},
	{
		name: 'EstatePlatformVueApp',
		type: 'sessionStorage',
		category: 'necessary',
		purpose: {
			sv: 'Håller dig inloggad och kommer ihåg dina uppgifter medan du använder tjänsten.',
			en: 'Keeps you signed in and remembers your details while you use the service.',
		},
		duration: untilTabClosed,
	},
	{
		name: 'OauthState',
		type: 'localStorage',
		category: 'necessary',
		purpose: {
			sv: 'Kontrollerar att inloggningen startades från den här webbläsaren.',
			en: 'Checks that the sign-in was started from this browser.',
		},
		duration: untilCleared,
	},
	{
		name: 'locale',
		type: 'localStorage',
		category: 'necessary',
		purpose: {
			sv: 'Kommer ihåg vilket språk du har valt.',
			en: 'Remembers which language you have chosen.',
		},
		duration: untilCleared,
	},
	{
		name: 'map-selected-base-layer',
		type: 'sessionStorage',
		category: 'necessary',
		purpose: {
			sv: 'Kommer ihåg vilken bakgrundskarta du har valt.',
			en: 'Remembers which background map you have chosen.',
		},
		duration: untilTabClosed,
	},
	{
		name: 'estate-buildings-sort',
		type: 'localStorage',
		category: 'necessary',
		purpose: {
			sv: 'Kommer ihåg hur du har valt att sortera byggnaderna på en fastighet.',
			en: 'Remembers how you have chosen to sort the buildings on an estate.',
		},
		duration: untilCleared,
	},
	{
		name: 'turkos-banners:dismissed',
		type: 'localStorage',
		category: 'necessary',
		purpose: {
			sv: 'Kommer ihåg vilka driftmeddelanden du har stängt.',
			en: 'Remembers which service messages you have closed.',
		},
		duration: untilCleared,
	},
	{
		name: 'turkos-release-banner:dismissed',
		type: 'localStorage',
		category: 'necessary',
		purpose: {
			sv: 'Kommer ihåg vilka meddelanden om nya versioner du har stängt.',
			en: 'Remembers which messages about new versions you have closed.',
		},
		duration: untilCleared,
	},
];

/** Call after Config has loaded the server variables. */
export function createEstateCookieConsent() {
	return createCookieConsent({
		version: 1,
		items,
		locale: () => String(unref(i18n.global.locale)),
		privacyPolicyUrl: Config.VUE_APP_GDPR_INFO_URL,
		infoUrl: '/kakor',
	});
}
