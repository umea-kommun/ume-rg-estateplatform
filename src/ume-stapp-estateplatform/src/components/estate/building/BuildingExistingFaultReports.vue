<template>
	<v-alert v-if="orders.length" class="existing-reports" icon="build">
		<div class="d-flex align-center justify-space-between flex-wrap ga-2">
			<span class="existing-reports-text">
				{{ t('component.buildingFaultReports.summary', orders.length) }}
			</span>
			<v-btn
				class="existing-reports-link"
				variant="text"
				color="primary"
				density="comfortable"
				append-icon="chevron_right"
				@click="openModal"
			>
				{{ t('component.buildingFaultReports.show') }}
			</v-btn>
		</div>
		<v-dialog
			v-model="open"
			class="estate-default"
			:max-width="640"
			aria-labelledby="existing-reports-title"
		>
			<v-card>
				<div class="content px-6 pt-5">
					<h2 id="existing-reports-title">
						{{ t('component.buildingFaultReports.title') }}
					</h2>
					<p class="hint">
						{{ t('component.buildingFaultReports.hint') }}
					</p>
					<building-fault-report-list :orders="orders" />
				</div>
				<v-card-actions>
					<v-btn class="close" @click="open = false">
						{{ t('app.nav.close') }}
					</v-btn>
				</v-card-actions>
			</v-card>
		</v-dialog>
	</v-alert>
</template>

<script setup lang="ts">
import { ref } from 'vue';
import { useI18n } from 'vue-i18n';
import { appInsights } from '@/plugins/appInsights';
import type { BuildingWorkOrder } from '@/utils/useBuildingWorkOrders';
import BuildingFaultReportList from './BuildingFaultReportList.vue';

const props = defineProps<{
	buildingId: number;
	orders: BuildingWorkOrder[];
	/** Where the link is shown, for tracking. */
	source: 'buildingDetails' | 'faultReport';
}>();

const { t } = useI18n();
const open = ref(false);

const openModal = () => {
	open.value = true;
	appInsights?.trackEvent({
		name: 'EstateExistingFaultReportsOpened',
		properties: {
			buildingId: props.buildingId,
			count: props.orders.length,
			source: props.source,
		},
	});
};
</script>

<style scoped lang="scss">
.existing-reports {
	font-size: size(16);
	border-radius: $border-radius;

	:deep(.v-alert__prepend .v-icon) {
		color: $grey-darken-3;
	}
}
.content {
	overflow-y: auto;
	max-height: calc(80vh - 100px);

	h2 {
		margin: 0 0 4px;
		font-size: size(22);
	}

	.hint {
		font-size: size(14);
		color: $grey-darken-3;
		margin: 0 0 16px;
	}
}
</style>
