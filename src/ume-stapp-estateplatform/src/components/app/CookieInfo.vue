<template>
	<app-content
		class="cookie-info estate-default"
		:size="AppContentSize.Narrow"
		:pageTitle="cookieConsent.texts.value.infoTitle"
	>
		<template #breadcrumbs>
			<nav-breadcrumbs class="mt-4 mb-2" :breadcrumbs="breadcrumbs" />
		</template>

		<div class="content py-4">
			<t-cookie-info :heading-level="1" />
		</div>
	</app-content>
</template>

<script setup lang="ts">
import { computed } from 'vue';
import { useI18n } from 'vue-i18n';
import { TCookieInfo, useCookieConsent } from '@turkos/cookie-consent';
import AppContent from '@/components/app/AppContent.vue';
import NavBreadcrumbs from '@/components/shared/NavBreadcrumbs.vue';
import { AppContentSize } from '@/models/Enums';
import { EstateRoutes } from '@/router/routes';

const { t, locale } = useI18n();
const cookieConsent = useCookieConsent();

const breadcrumbs = computed(() => {
	if (!locale.value) return [];
	return [
		{
			title: t('component.appHeader.menu.about'),
			to: { name: EstateRoutes.AboutWebsite },
		},
		{
			title: cookieConsent.texts.value.infoTitle,
			to: { name: EstateRoutes.CookieInfo },
		},
	];
});
</script>

<style scoped lang="scss">
.cookie-info {
	.content {
		max-width: 760px;
		margin: 0 auto;
	}

	:deep(h1) {
		font-size: size(36);
		line-height: 1.2;
	}
}
</style>
