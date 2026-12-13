import { ref, watch, type Ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { buildTabLocation, resolveTabFromRoute } from './tabRouteHelpers.ts';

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

  const initial = resolveTabFromRoute(validTabs, defaultTab, route);
  const activeTab = ref<T>(initial.tab) as Ref<T>;

  if (basePath && initial.hasLegacyQuery) {
    router.replace(buildTabLocation(initial.tab, defaultTab, basePath, route.query));
  }

  watch(
    () => [route.path, route.meta?.tab, route.query.tab] as const,
    () => {
      const next = resolveTabFromRoute(validTabs, defaultTab, route);
      if (next.tab !== activeTab.value) {
        activeTab.value = next.tab;
      }
      if (basePath && next.hasLegacyQuery) {
        router.replace(buildTabLocation(next.tab, defaultTab, basePath, route.query));
      }
    }
  );

  watch(activeTab, (tab) => {
    if (basePath) {
      const target = buildTabLocation(tab, defaultTab, basePath, route.query);
      if (route.path !== target.path || route.query.tab !== undefined) {
        router.replace(target);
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
