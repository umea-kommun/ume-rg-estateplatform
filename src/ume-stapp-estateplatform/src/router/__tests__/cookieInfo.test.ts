import { describe, expect, test, vi } from 'vitest';
import router from '@/router';
import store from '@/store/store';
import { AppRoutes, EstateRoutes } from '@/router/routes';

vi.mock('@/utils/useFeatureFlags', () => ({
	useFeatureFlags: () => ({
		loadFeatures: async () => undefined,
		isEnabled: () => true,
	}),
}));
vi.mock('@/utils/useCurrentUser', () => ({
	useCurrentUser: () => ({
		loadCurrentUser: async () => undefined,
		canCreateWorkOrderType: () => true,
	}),
}));

describe('Cookie info route', () => {
	test('can be opened without logging in', async () => {
		expect(store.state.user.isAuthenticated).toBe(false);

		await router.push('/kakor');

		expect(router.currentRoute.value.name).toBe(EstateRoutes.CookieInfo);
	});

	test('the about page still needs a login', async () => {
		await router.push('/om-webbplatsen');

		expect(router.currentRoute.value.name).toBe(AppRoutes.AuthLogin);
	});
});
