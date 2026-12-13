import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { getJobIcon, getJobColor } from '../jobMeta.ts';

describe('jobMeta', () => {
  it('returns dedicated icon and color for all 7 recurring jobs', () => {
    const expectedIds = [
      'drive-guard-audit',
      'email-cleanup',
      'bank-telemetry',
      'calendar-extractor',
      'daily-digest',
      'google-token-health',
      'db-maintenance',
    ];

    for (const id of expectedIds) {
      assert.notEqual(getJobIcon(id), 'pi pi-cog');
      assert.ok(getJobColor(id).startsWith('color-'));
    }
  });

  it('falls back to default icon and color for unknown job ids', () => {
    assert.equal(getJobIcon('unknown-job'), 'pi pi-cog');
    assert.equal(getJobColor('unknown-job'), 'color-blue');
  });
});
