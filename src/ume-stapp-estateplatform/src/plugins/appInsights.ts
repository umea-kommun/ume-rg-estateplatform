// Duplicated from ume-rg-myplatform @ 84b4a5dc
// src/ume-stapp-minasidor/src/plugins/appInsights.ts
import { ApplicationInsights, Util } from '@microsoft/applicationinsights-web';
import type { CookieConsent } from '@turkos/cookie-consent';
import { startAppInsightsOnConsent } from '@turkos/cookie-consent/appinsights';
import { RouteLocationNormalizedLoadedGeneric, Router } from 'vue-router';

/** The running instance, or undefined when the user hasn't accepted statistics cookies. */
export let appInsights: ApplicationInsights | undefined;

function isSamePage(
	to: RouteLocationNormalizedLoadedGeneric,
	from: RouteLocationNormalizedLoadedGeneric
) {
	return (
		to.name === from.name &&
		to.path === from.path &&
		JSON.stringify(to.params ?? {}) === JSON.stringify(from.params ?? {})
	);
}

export default {
	install(
		app: unknown,
		{
			baseName,
			appInsightsConfig,
			router,
			cookieConsent,
			onStart,
			onStop,
		}: {
			baseName: string;
			appInsightsConfig: { [key: string]: string | boolean | number };
			router: Router;
			cookieConsent: CookieConsent;
			onStart?: (appInsights: ApplicationInsights) => void;
			onStop?: () => void;
		}
	): void {
		if (!appInsightsConfig.connectionString) {
			console.warn(
				'Please provide connection string for Application Insights, logging is disabled.'
			);
			return;
		}

		const pageName = (name: unknown) => baseName + ' / ' + String(name);
		let trackedPage: string | undefined;

		startAppInsightsOnConsent(cookieConsent, {
			create: () =>
				new ApplicationInsights({ config: appInsightsConfig }),
			onStart: (instance) => {
				appInsights = instance;
				onStart?.(instance);
				// The page the user accepted on hasn't been tracked yet
				const route = router?.currentRoute.value;
				if (route?.name) {
					instance.trackPageView({
						name: pageName(route.name),
						uri: location.href,
					});
				}
			},
			onStop: () => {
				appInsights = undefined;
				trackedPage = undefined;
				onStop?.();
			},
		});

		// Track route change (same way as done in 'vue-application-insights' that we used before)
		if (router) {
			router.beforeEach((route, from, next) => {
				if (appInsights && !(from && isSamePage(route, from))) {
					trackedPage = pageName(route.name?.toString());
					appInsights.context.telemetryTrace.traceID =
						Util.generateW3CId();
					appInsights.context.telemetryTrace.name =
						route.name?.toString();
					appInsights.startTrackPage(trackedPage);
				}
				next();
			});

			router.afterEach((route, from) => {
				if (from && isSamePage(route, from)) {
					return;
				}

				const name = pageName(route.name?.toString());
				if (!appInsights || trackedPage !== name) return;
				const url =
					location.protocol + '//' + location.host + route.fullPath;
				appInsights.stopTrackPage(name, url);
				appInsights.flush();
				trackedPage = undefined;
			});
		}
	},
};
