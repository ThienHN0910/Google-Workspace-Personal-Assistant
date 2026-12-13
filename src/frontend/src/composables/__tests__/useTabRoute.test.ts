import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { resolveTabFromRoute, buildTabLocation } from '../tabRouteHelpers.ts';

const EMAIL_TABS = ['inbox', 'reviews', 'drafts', 'rules', 'logs'] as const;

describe('tabRouteHelpers', () => {
  it('prefers valid legacy ?tab= query over route meta.tab and flags legacy redirect', () => {
    const resolved = resolveTabFromRoute(EMAIL_TABS, 'inbox', {
      query: { tab: 'drafts', page: '2' },
      meta: { tab: 'inbox' },
    });

    assert.deepEqual(resolved, { tab: 'drafts', hasLegacyQuery: true });
  });

  it('falls back to route meta.tab or defaultTab when ?tab= is missing or invalid', () => {
    assert.deepEqual(
      resolveTabFromRoute(EMAIL_TABS, 'inbox', {
        query: { tab: 'unknown' },
        meta: { tab: 'logs' },
      }),
      { tab: 'logs', hasLegacyQuery: false }
    );

    assert.deepEqual(
      resolveTabFromRoute(EMAIL_TABS, 'inbox', {
        query: {},
        meta: {},
      }),
      { tab: 'inbox', hasLegacyQuery: false }
    );
  });

  it('builds clean nested sub-routes while stripping legacy tab query param', () => {
    assert.deepEqual(
      buildTabLocation('drafts', 'inbox', '/email', { tab: 'drafts', filter: 'unread' }),
      { path: '/email/drafts', query: { filter: 'unread' } }
    );

    assert.deepEqual(
      buildTabLocation('inbox', 'inbox', '/email', { tab: 'inbox' }),
      { path: '/email', query: {} }
    );
  });
});
