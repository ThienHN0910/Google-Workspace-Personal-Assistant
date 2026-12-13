export interface TabRouteLike {
  query: Record<string, unknown>;
  meta?: Record<string, unknown>;
}

export function normalizeTab<T extends string>(
  validTabs: readonly T[],
  raw: unknown
): T | null {
  const val = Array.isArray(raw) ? raw[0] : raw;
  return typeof val === 'string' && (validTabs as readonly string[]).includes(val)
    ? (val as T)
    : null;
}

export function resolveTabFromRoute<T extends string>(
  validTabs: readonly T[],
  defaultTab: T,
  route: TabRouteLike
): { tab: T; hasLegacyQuery: boolean } {
  const queryTab = normalizeTab(validTabs, route.query.tab);
  if (queryTab) return { tab: queryTab, hasLegacyQuery: true };
  const metaTab = normalizeTab(validTabs, route.meta?.tab);
  return { tab: metaTab ?? defaultTab, hasLegacyQuery: false };
}

export function buildTabLocation<T extends string, Q extends Record<string, unknown>>(
  tab: T,
  defaultTab: T,
  basePath: string,
  currentQuery: Q
): { path: string; query: Q } {
  const restQuery = { ...currentQuery };
  delete restQuery.tab;
  return {
    path: tab === defaultTab ? basePath : `${basePath}/${tab}`,
    query: restQuery,
  };
}
