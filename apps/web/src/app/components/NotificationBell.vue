<script setup lang="ts">
/**
 * @component NotificationBell
 * 頁首的通知鈴鐺：未讀則數、最近的跟進到期通知（一筆待辦一則，同一專案可有多則），點通知會標為已讀並開啟該專案的跟進紀錄；
 * 跟進到期通知可以直接按「完成」把那筆待辦標為已完成，通知隨即消失。
 * 未讀則數每分鐘自動更新；打開面板時再更新一次。
 */
import { computed, ref, watch } from 'vue';
import { BellOutlined } from '@ant-design/icons-vue';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/vue-query';
import { message } from 'ant-design-vue';
import { completeFollowUpApi, followUpDue } from '@/shared/services/followup-service';
import { useMe } from '@/app/composables/use-me';
import { listNotificationsApi, markAllNotificationsReadApi, markNotificationReadApi, type NotificationItem } from '@/shared/services/notification-service';
import { withBasePath } from '@/shared/utils/base-path';

const queryClient = useQueryClient();
const { can } = useMe();
const canComplete = can('followups', 'update');
const open = ref(false);
const page = ref(1);
const pageSize = 8;

const list = useQuery({
  queryKey: ['notifications', page],
  queryFn: () => listNotificationsApi({ page: page.value, pageSize }),
  placeholderData: keepPreviousData,
  refetchInterval: 60_000,
});
const unread = computed(() => list.data.value?.unreadCount ?? 0);
const total = computed(() => list.data.value?.total ?? 0);

watch(open, (value) => {
  if (!value) return;
  page.value = 1;
  list.refetch();
});

const refresh = () => queryClient.invalidateQueries({ queryKey: ['notifications'] });
const markRead = useMutation({ mutationFn: markNotificationReadApi, onSuccess: refresh });
const markAll = useMutation({ mutationFn: markAllNotificationsReadApi, onSuccess: refresh });
// 完成後待辦、專案頁與專案列表的下次聯絡也跟著變，一起重新整理。
const complete = useMutation({
  mutationFn: completeFollowUpApi,
  onSuccess: async () => {
    message.success('已標為完成');
    await Promise.all(['notifications', 'followup-todo', 'followups', 'project'].map((key) => queryClient.invalidateQueries({ queryKey: [key] })));
  },
  onError: (error: Error) => message.error(error.message),
});

/** 通知的狀態文字：到期日與今天的距離。 */
function statusText(item: NotificationItem) {
  const due = followUpDue(item.dueOn, item.project?.status);
  if (due.state === 'overdue') return `已逾期 ${-due.days} 天`;
  return due.state === 'today' ? '今天到期' : `${due.days} 天後`;
}

function openItem(item: NotificationItem) {
  if (!item.readAt) markRead.mutate(item.id);
  const tab = item.type === 'followup_due' ? 'followups' : 'quotes';
  window.location.assign(withBasePath(`/projects/detail?id=${item.projectId}&tab=${tab}`));
}

function itemTitle(item: NotificationItem): string {
  const projectText = `${item.project?.projectNo ?? ''} ${item.project?.name ?? ''}`.trim();
  if (item.type === 'quote_client_accepted') return `客戶線上簽回接受報價：${projectText}`;
  if (item.type === 'quote_client_rejected') return `客戶線上婉拒報價：${projectText}`;
  return `跟進到期：${projectText}`;
}
</script>

<template>
  <a-popover v-model:open="open" trigger="click" placement="bottomRight" overlay-class-name="notification-popover">
    <a-badge :count="unread" :overflow-count="99" :offset="[-4, 4]">
      <a-button type="text" shape="circle" aria-label="通知"><BellOutlined style="font-size: 18px" /></a-button>
    </a-badge>
    <template #title>
      <div class="head">
        <span>通知</span>
        <a-button type="link" size="small" :disabled="!unread" :loading="markAll.isPending.value" @click="markAll.mutate()">全部標為已讀</a-button>
      </div>
    </template>
    <template #content>
      <a-empty v-if="!list.data.value?.items.length" description="沒有通知" :image-style="{ height: '48px' }" />
      <ul v-else class="items">
        <li v-for="item in list.data.value.items" :key="item.id" :class="{ read: item.readAt }" @click="openItem(item)">
          <span v-if="!item.readAt" class="dot" />
          <div class="body">
            <div class="title">{{ itemTitle(item) }}</div>
            <div v-if="item.followUpSubject" class="subject">{{ item.followUpSubject }}</div>
            <div class="meta">
              <template v-if="item.type === 'followup_due'">
                {{ item.project?.clientName }} ・ 約定 {{ item.dueOn }}
                <a-tag color="red" class="tag app-display-tag">{{ statusText(item) }}</a-tag>
                <a-button v-if="canComplete && item.followUpId" size="small" type="link" class="done" :loading="complete.isPending.value && complete.variables.value === item.followUpId" @click.stop="complete.mutate(item.followUpId)">完成</a-button>
              </template>
              <template v-else-if="item.type === 'quote_client_accepted'">
                {{ item.project?.clientName }} ・ {{ item.dueOn }}
                <a-tag color="green" class="tag app-display-tag">客戶已簽回</a-tag>
              </template>
              <template v-else>
                {{ item.project?.clientName }} ・ {{ item.dueOn }}
                <a-tag color="volcano" class="tag app-display-tag">客戶婉拒</a-tag>
              </template>
            </div>
          </div>
        </li>
      </ul>
      <a-pagination v-if="total > pageSize" v-model:current="page" :total="total" :page-size="pageSize" size="small" simple class="pager" />
    </template>
  </a-popover>
</template>

<style>
.notification-popover .ant-popover-inner-content {
  width: 380px;
  max-width: calc(100vw - 32px);
}
</style>

<style scoped>
.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.items {
  margin: 0;
  padding: 0;
  list-style: none;
}
.items li {
  display: flex;
  gap: 8px;
  padding: 10px 8px;
  border-bottom: 1px solid #f0f0f0;
  cursor: pointer;
}
.items li:hover {
  background: #fafafa;
}
.items li.read .title {
  font-weight: 400;
  color: #666;
}
.dot {
  flex: none;
  width: 8px;
  height: 8px;
  margin-top: 7px;
  border-radius: 50%;
  background: #1677ff;
}
.items li.read {
  padding-left: 24px;
}
.title {
  font-weight: 600;
  line-height: 1.5;
}
.subject {
  margin-top: 2px;
  line-height: 1.5;
}
.items li.read .subject {
  color: #666;
}
.meta {
  margin-top: 2px;
  color: #888;
  font-size: 12px;
}
.tag {
  margin-left: 6px;
}
.done {
  padding: 0 4px;
  height: auto;
}
.pager {
  margin-top: 8px;
  text-align: center;
}
</style>
