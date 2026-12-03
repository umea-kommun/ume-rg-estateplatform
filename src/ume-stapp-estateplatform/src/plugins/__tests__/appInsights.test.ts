import { beforeEach, describe, expect, test, vi } from 'vitest';
import { createMemoryHistory, createRouter, type Router } from 'vue-router';
import { createCookieConsent } from '@turkos/cookie-consent';

const sdk = vi.hoisted(() => {
	class FakeAppInsights {
		context = {
			telemetryTrace: {} as Record<string, unknown>,
			user: { id: 'user-1' },
			getSessionId: () => 'session-1',
		};
		initializers: ((item: object) => void)[] = [];
		loadAppInsights = vi.fn();
		unload = vi.fn();
		trackPageView = vi.fn<
			(pageView: { name: string; uri: string }) => void
		>(() => {
			for (const initializer of this.initializers) {
				initializer({ ext: { app: { sesId: 'captured-session' } } });
			}
		});
		startTrackPage = vi.fn();
		stopTrackPage = vi.fn();
		flush = vi.fn();
		addTelemetryInitializer = vi.fn((initializer: (item: object) => void) =>
			this.initializers.push(initializer)
		);
		constructor() {
			sdk.instances.push(this);
		}
	}
	return { FakeAppInsights, instances: [] as FakeAppInsights[] };
});

vi.mock('@microsoft/applicationinsights-web', () => ({
	ApplicationInsights: sdk.FakeAppInsights,
	Util: { generateW3CId: () => 'trace-id' },
}));
vi.mock('@/utils/Config', () => ({ default: {} }));
vi.mock('@/Config', () => ({ default: {} }));

const page = { template: '<div />' };

async function setup(connectionString = 'InstrumentationKey=test') {
	vi.resetModules();
	const pluginModule = await import('@/plugins/appInsights');
	const plugin = pluginModule.default;
	const context = await import('@/utils/appInsightsContext');
	const { createHttpClient } = await import('@/utils/httpClient');

	const router: Router = createRouter({
		history: createMemoryHistory(),
		routes: [
			{ path: '/', name: 'Estate.EstateHome', component: page },
			{ path: '/kakor', name: 'Estate.CookieInfo', component: page },
		],
	});
	const cookieConsent = createCookieConsent({ version: 1 });
	plugin.install(
		{},
		{
			baseName: 'estateplatform',
			appInsightsConfig: { connectionString },
			router,
			cookieConsent,
			onStart: context.trackAppInsightsContext,
			onStop: context.clearAppInsightsContext,
		}
	);

	async function sentHeaders() {
		const client = createHttpClient({
			adapter: async (config) => ({
				data: null,
				status: 200,
				statusText: 'OK',
				headers: {},
				config,
			}),
		});
		const response = await client.get('/api');
		return {
			session: response.config.headers['X-AI-Session-Id'],
			user: response.config.headers['X-AI-User-Id'],
		};
	}

	return {
		router,
		cookieConsent,
		sentHeaders,
		current: () => pluginModule.appInsights,
	};
}

beforeEach(() => {
	localStorage.clear();
	sdk.instances.length = 0;
});

describe('App Insights cookie consent', () => {
	test('Does not start or send ids before consent', async () => {
		const { router, current, sentHeaders } = await setup();

		await router.push('/');
		await router.push('/kakor');

		expect(sdk.instances).toHaveLength(0);
		expect(current()).toBeUndefined();
		expect(await sentHeaders()).toEqual({
			session: undefined,
			user: undefined,
		});
	});

	test('Starts on consent and tracks the current page once', async () => {
		const { router, cookieConsent, current, sentHeaders } = await setup();
		await router.push('/kakor');

		cookieConsent.acceptAll();

		expect(sdk.instances).toHaveLength(1);
		const instance = sdk.instances[0];
		expect(current()).toBe(instance);
		expect(instance.loadAppInsights).toHaveBeenCalledOnce();
		expect(instance.trackPageView).toHaveBeenCalledOnce();
		expect(instance.trackPageView.mock.calls[0][0].name).toBe(
			'estateplatform / Estate.CookieInfo'
		);
		expect(await sentHeaders()).toEqual({
			session: 'session-1',
			user: 'user-1',
		});

		await router.push('/');
		expect(instance.startTrackPage).toHaveBeenCalledWith(
			'estateplatform / Estate.EstateHome'
		);
		expect(instance.stopTrackPage).toHaveBeenCalledOnce();
		expect(instance.trackPageView).toHaveBeenCalledOnce();
	});

	test('Stops tracking and sending ids when consent is withdrawn', async () => {
		const { router, cookieConsent, current, sentHeaders } = await setup();
		await router.push('/');
		cookieConsent.acceptAll();
		const instance = sdk.instances[0];
		expect(instance.trackPageView).toHaveBeenCalledOnce();

		cookieConsent.necessaryOnly();
		await router.push('/kakor');

		expect(instance.unload).toHaveBeenCalledOnce();
		expect(current()).toBeUndefined();
		expect(instance.startTrackPage).not.toHaveBeenCalled();
		expect(await sentHeaders()).toEqual({
			session: undefined,
			user: undefined,
		});
	});

	test('Starts at once with a saved consent and tracks the first page once', async () => {
		createCookieConsent({ version: 1 }).acceptAll();
		const { router } = await setup();
		const instance = sdk.instances[0];
		expect(instance.trackPageView).not.toHaveBeenCalled();

		await router.push('/');

		expect(instance.startTrackPage).toHaveBeenCalledOnce();
		expect(instance.stopTrackPage).toHaveBeenCalledOnce();
		expect(instance.trackPageView).not.toHaveBeenCalled();
	});

	test('Does not track a new page when only the query or hash changes', async () => {
		const { router, cookieConsent } = await setup();
		await router.push('/');
		cookieConsent.acceptAll();
		const instance = sdk.instances[0];
		await router.push('/kakor');

		await router.push('/kakor?flik=statistik');
		await router.push('/kakor?flik=statistik#ditt-val');

		expect(instance.startTrackPage).toHaveBeenCalledOnce();
		expect(instance.stopTrackPage).toHaveBeenCalledOnce();
	});
});

describe('App Insights without a connection string', () => {
	test('Never starts and lists no App Insights cookies', async () => {
		const warn = vi
			.spyOn(console, 'warn')
			.mockImplementation(() => undefined);
		const { router, cookieConsent, current, sentHeaders } = await setup('');

		cookieConsent.acceptAll();
		await router.push('/kakor');

		expect(warn).toHaveBeenCalledOnce();
		expect(sdk.instances).toHaveLength(0);
		expect(current()).toBeUndefined();
		expect(cookieConsent.items.value).toEqual([]);
		expect(await sentHeaders()).toEqual({
			session: undefined,
			user: undefined,
		});
		warn.mockRestore();
	});
});
