<!-- Duplicated from ume-rg-myplatform @ 84b4a5dc
     src/ume-stapp-minasidor/src/App.vue -->
<template>
	<v-app id="app" :class="'route-' + routeName">
		<t-cookie-consent />

		<app-error-snackbar />

		<!-- Render any confirm dialogs -->
		<t-confirm-dialog />

		<!-- Display warning about automatic logout due to inactivity or log out message -->
		<auth-notification />

		<!-- App Header -->
		<app-header :size="contentSize" />

		<!-- Sizes your content based upon application components -->
		<v-main id="main-content">
			<!-- Render component per route -->
			<div class="route-view-container">
				<app-error v-if="isFullPageError" />
				<router-view v-show="!isFullPageError" :size="contentSize" />
			</div>
		</v-main>
		<app-footer :size="contentSize" />
	</v-app>
</template>

<script setup lang="ts">
import { useRoute } from 'vue-router';
import AppErrorSnackbar from './components/app/AppErrorSnackbar.vue';
import AppError from './components/app/AppError.vue';
import AppHeader from '@/components/app/AppHeader.vue';
import AppFooter from '@/components/app/AppFooter.vue';
import AuthNotification from '@/components/auth/AuthNotification.vue';
import { AppContentSize } from '@/models/Enums';
import { computed } from 'vue';
import { TConfirmDialog } from '@turkos/components';
import { TCookieConsent } from '@turkos/cookie-consent';
import { useStore } from 'vuex';
import { IRootState } from './models/Interfaces';

const store = useStore<IRootState>();
const route = useRoute();
const routeName = computed(() => route.name?.toString());

const isFullPageError = computed(() => {
	return store.state.error?.errorPage?.visible;
});

const contentSize = computed(() => {
	return route.meta.contentSize as AppContentSize;
});
</script>

<style scoped lang="scss">
// Lines the cookie banner up with the footer
#app {
	--tcc-banner-content-width: #{$site-max-width};
	--tcc-banner-padding-x: #{$site-horizontal-padding};
}

.route-view-container {
	// prevents footer from jumping up and down when navigating between routes
	-webkit-box-flex: 1;
	-ms-flex: 1 1 auto;
	flex: 1 1 auto;
	max-width: 100%;
	position: relative;
}
</style>
