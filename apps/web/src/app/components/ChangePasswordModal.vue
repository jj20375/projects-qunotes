<script setup lang="ts">
/**
 * @component ChangePasswordModal
 * 登入者自行修改密碼視窗：從頁首右上角使用者選單開啟，任何登入者都能使用，
 * 不需要「帳號與成員」權限。成功後所有裝置的登入都會失效，因此直接導回登入頁。
 */
import { message } from 'ant-design-vue';
import { reactive, ref, watch } from 'vue';
import { changePasswordApi } from '@/shared/services/auth-service';
import { withBasePath } from '@/shared/utils/base-path';

const props = defineProps<{ open: boolean }>();
const emit = defineEmits<{ close: [] }>();

const MIN_LENGTH = 8;
const form = reactive({ currentPassword: '', newPassword: '', confirmPassword: '' });
const saving = ref(false);
const error = ref('');

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    Object.assign(form, { currentPassword: '', newPassword: '', confirmPassword: '' });
    error.value = '';
  },
);

function validate(): string {
  if (!form.currentPassword) return '請輸入目前密碼。';
  if (form.newPassword.length < MIN_LENGTH) return `新密碼至少需要 ${MIN_LENGTH} 碼。`;
  if (form.newPassword === form.currentPassword) return '新密碼不可與目前密碼相同。';
  if (form.newPassword !== form.confirmPassword) return '兩次輸入的新密碼不一致。';
  return '';
}

async function submit() {
  error.value = validate();
  if (error.value) return;
  saving.value = true;
  try {
    await changePasswordApi({ currentPassword: form.currentPassword, newPassword: form.newPassword });
    message.success('密碼已更新，請用新密碼重新登入。');
    window.setTimeout(() => window.location.assign(withBasePath('/login')), 800);
  } catch (caught) {
    error.value = (caught as Error).message;
    saving.value = false;
  }
}
</script>

<template>
  <a-modal
    :open="open"
    title="修改密碼"
    width="420px"
    ok-text="更新密碼"
    :confirm-loading="saving"
    @ok="submit"
    @cancel="emit('close')"
  >
    <a-form layout="vertical" @submit.prevent="submit">
      <a-form-item label="目前密碼" required>
        <a-input-password v-model:value="form.currentPassword" autocomplete="current-password" />
      </a-form-item>
      <a-form-item label="新密碼" required :extra="`至少 ${MIN_LENGTH} 碼`">
        <a-input-password v-model:value="form.newPassword" autocomplete="new-password" />
      </a-form-item>
      <a-form-item label="確認新密碼" required>
        <a-input-password v-model:value="form.confirmPassword" autocomplete="new-password" @press-enter="submit" />
      </a-form-item>
    </a-form>
    <a-alert v-if="error" type="error" :message="error" show-icon />
    <a-typography-text type="secondary" class="hint">更新後所有裝置都會登出，需要用新密碼重新登入。</a-typography-text>
  </a-modal>
</template>

<style scoped>
.hint {
  display: block;
  margin-top: 12px;
  font-size: 13px;
}
</style>
