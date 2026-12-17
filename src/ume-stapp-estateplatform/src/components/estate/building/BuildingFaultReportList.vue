<template>
	<ul class="report-list">
		<li v-for="(order, index) in orders" :key="index" class="report">
			<span class="report-text">
				<span class="report-title">{{ order.title }}</span>
				<span v-if="placeOf(order)" class="report-place">
					{{ placeOf(order) }}
				</span>
			</span>
			<span class="report-meta">
				<time
					class="report-date"
					:datetime="order.reportedAt"
					:title="formatFullDate(new Date(order.reportedAt), locale)"
				>
					{{ formatRecentDate(new Date(order.reportedAt), locale) }}
				</time>
				<work-order-status
					:order="{ displayStatus: order.displayStatus }"
				/>
			</span>
		</li>
	</ul>
</template>

<script setup lang="ts">
import { useI18n } from 'vue-i18n';
import WorkOrderStatus from '@/components/estate/workOrders/WorkOrderStatus.vue';
import type { BuildingWorkOrder } from '@/utils/useBuildingWorkOrders';
import { formatFullDate, formatRecentDate } from '@/utils/formatRecentDate';

defineProps<{
	orders: BuildingWorkOrder[];
}>();

const { t, locale } = useI18n();

function placeOf(order: BuildingWorkOrder): string | null {
	if (order.location === 'Outdoor') {
		return t('component.buildingFaultReports.outdoor');
	}
	if (!order.roomName) return null;
	return order.floorName
		? t('component.buildingFaultReports.floorRoom', {
				floor: order.floorName,
				room: order.roomName,
		  })
		: t('component.buildingFaultReports.room', { room: order.roomName });
}
</script>

<style scoped lang="scss">
.report-list {
	list-style: none;
	padding: 0;
	margin: 0;
	border: solid 1px $grey-lighten-3;
	border-radius: $border-radius;
}
.report {
	display: flex;
	align-items: center;
	justify-content: space-between;
	gap: 12px;
	padding: 10px 16px;

	& + .report {
		border-top: solid 1px $grey-lighten-3;
	}

	@media only screen and (max-width: $estate-mobile-threshold) {
		flex-direction: column;
		align-items: flex-start;
		gap: 6px;
	}
}
.report-text {
	display: flex;
	flex-direction: column;
	gap: 2px;
	min-width: 0;
}
.report-title {
	font-size: size(16);
	overflow-wrap: anywhere;
}
.report-place {
	font-size: size(14);
	color: $grey-darken-3;
	overflow-wrap: anywhere;
}
.report-meta {
	display: flex;
	align-items: center;
	gap: 12px;
	flex-shrink: 0;
}
.report-date {
	font-size: size(14);
	color: $grey-darken-3;
	white-space: nowrap;
}
</style>
