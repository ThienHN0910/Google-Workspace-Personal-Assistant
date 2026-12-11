import { ref, watch, type Ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

/**
 * Keeps a view's active tab synchronized with clean nested paths (when `basePath` is given,
 * e.g. `/email/reviews`) and falls back to or redirects legacy `?tab=...` query parameters.
 */
export function useTabRoute<T extends string>(
  validTabs: readonly T[],
  defaultTab: T,
  basePath?: string
): Ref<T> {
  const route = useRoute();
  const router = useRouter();

  const normalize = (raw: unknown): T | null => {
    const val = Array.isArray(raw) ? raw[0] : raw;
    return typeof val === 'string' && (validTabs as readonly string[]).includes(val)
      ? (val as T)
      : null;
  };

  const targetPathFor = (tab: T): string => {
    if (!basePath) return route.path;
    return tab === defaultTab ? basePath : `${basePath}/${tab}`;
  };

  const resolveFromRoute = (): { tab: T; hasLegacyQuery: boolean } => {
    const queryTab = normalize(route.query.tab);
    if (queryTab) return { tab: queryTab, hasLegacyQuery: true };
    const metaTab = normalize(route.meta?.tab);
    return { tab: metaTab ?? defaultTab, hasLegacyQuery: false };
  };

  const initial = resolveFromRoute();
  const activeTab = ref<T>(initial.tab) as Ref<T>;

  if (basePath && initial.hasLegacyQuery) {
    const restQuery = { ...route.query };
    delete restQuery.tab;
    router.replace({ path: targetPathFor(initial.tab), query: restQuery });
  }

  watch(
    () => [route.path, route.meta?.tab, route.query.tab] as const,
    () => {
      const next = resolveFromRoute();
      if (next.tab !== activeTab.value) {
        activeTab.value = next.tab;
      }
      if (basePath && next.hasLegacyQuery) {
        const restQuery = { ...route.query };
        delete restQuery.tab;
        router.replace({ path: targetPathFor(next.tab), query: restQuery });
      }
    }
  );

  watch(activeTab, (tab) => {
    if (basePath) {
      const target = targetPathFor(tab);
      if (route.path !== target || route.query.tab !== undefined) {
        const restQuery = { ...route.query };
        delete restQuery.tab;
        router.replace({ path: target, query: restQuery });
      }
      return;
    }

    const current = route.query.tab;
    if (current !== tab && !(tab === defaultTab && !current)) {
      router.replace({ query: { ...route.query, tab } });
    }
  });

  return activeTab;
}
