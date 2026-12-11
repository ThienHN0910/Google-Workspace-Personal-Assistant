import { ref, watch, type Ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

/**
 * Keeps a view's active tab synchronized with the `?tab=...` query parameter so links
 * (e.g. `/settings?tab=jobs`, `/email?tab=reviews`) and browser refreshes preserve context.
 */
export function useTabRoute<T extends string>(validTabs: readonly T[], defaultTab: T): Ref<T> {
  const route = useRoute();
  const router = useRouter();

  const normalize = (raw: unknown): T => {
    const val = Array.isArray(raw) ? raw[0] : raw;
    return typeof val === 'string' && (validTabs as readonly string[]).includes(val)
      ? (val as T)
      : defaultTab;
  };

  const activeTab = ref<T>(normalize(route.query.tab)) as Ref<T>;

  watch(
    () => route.query.tab,
    (next) => {
      const normalized = normalize(next);
      if (normalized !== activeTab.value) {
        activeTab.value = normalized;
      }
    }
  );

  watch(activeTab, (tab) => {
    const current = route.query.tab;
    if (current !== tab && !(tab === defaultTab && !current)) {
      router.replace({ query: { ...route.query, tab } });
    }
  });

  return activeTab;
}
