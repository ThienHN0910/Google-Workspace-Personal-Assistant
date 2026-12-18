<template>
  <Toast position="top-right" />
  <router-view />
</template>

<script setup lang="ts">
import { onMounted, watch } from 'vue';
import Toast from 'primevue/toast';
import { useToast } from 'primevue/usetoast';
import { initSignalR, registerToastTrigger, stopSignalR } from '@/services/notification.service';
import { useAuthStore } from '@/stores/auth.store';

const toast = useToast();
const authStore = useAuthStore();

onMounted(() => {
  registerToastTrigger((payload) => {
    toast.add({
      severity: payload.severity,
      summary: payload.summary,
      detail: payload.detail,
      life: payload.life ?? 4000,
    });
  });
});

watch(() => authStore.token, async (token) => {
  if (token) await initSignalR();
  else await stopSignalR();
}, { immediate: true });
</script>
