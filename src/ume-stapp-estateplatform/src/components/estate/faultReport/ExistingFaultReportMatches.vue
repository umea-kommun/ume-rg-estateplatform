<template>
	<v-alert
		v-if="matches.length"
		tag="section"
		class="matches"
		icon="build"
		aria-labelledby="existing-report-matches-title"
	>
		<h3 id="existing-report-matches-title">
			{{
				outdoor
					? t('component.buildingFaultReports.outdoorMatchesTitle')
					: t('component.buildingFaultReports.roomMatchesTitle')
			}}
		</h3>
		<p class="hint">
			{{ t('component.buildingFaultReports.matchesHint') }}
		</p>
		<building-fault-report-list :orders="matches" />
	</v-alert>
</template>

<script setup lang="ts">
import { computed, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { appInsights } from '@/plugins/appInsights';
import type { BuildingWorkOrder } from '@/utils/useBuildingWorkOrders';
import BuildingFaultReportList from '@/components/estate/building/BuildingFaultReportList.vue';

const props = defineProps<{
	buildingId: number;
	orders: BuildingWorkOrder[];
	roomId: number | null;
	outdoor: boolean;
}>();

const { t } = useI18n();

const matches = computed(() => {
	if (props.outdoor) {
		return props.orders.filter((o) => o.location === 'Outdoor');
	}
	if (props.roomId === null) return [];
	return props.orders.filter((o) => o.roomId === props.roomId);
});

watch(
	() => [props.roomId, props.outdoor, matches.value.length > 0] as const,
	([roomId, outdoor, shown]) => {
		if (!shown) return;
		appInsights?.trackEvent({
			name: 'EstateExistingFaultReportMatchesShown',
			properties: {
				buildingId: props.buildingId,
				roomId,
				outdoor,
				count: matches.value.length,
			},
		});
	},
	{ immediate: true }
);
</script>

<style scoped lang="scss">
.matches {
	border-radius: $border-radius;

	:deep(.v-alert__prepend .v-icon) {
		color: $grey-darken-3;
	}

	h3 {
		margin: 0 0 4px;
		font-size: size(16);
	}

	.hint {
		font-size: size(14);
		color: $grey-darken-3;
		margin: 0 0 12px;
	}

	:deep(.report-list) {
		background-color: rgb(var(--v-theme-surface));
	}
}
</style>
