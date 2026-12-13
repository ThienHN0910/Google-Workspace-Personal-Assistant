const JOB_ICONS: Record<string, string> = {
  'drive-guard-audit': 'pi pi-shield',
  'email-cleanup': 'pi pi-inbox',
  'bank-telemetry': 'pi pi-wallet',
  'calendar-extractor': 'pi pi-calendar',
  'daily-digest': 'pi pi-chart-bar',
  'google-token-health': 'pi pi-key',
  'db-maintenance': 'pi pi-database',
};

const JOB_COLORS: Record<string, string> = {
  'drive-guard-audit': 'color-red',
  'email-cleanup': 'color-indigo',
  'bank-telemetry': 'color-emerald',
  'calendar-extractor': 'color-amber',
  'daily-digest': 'color-indigo',
  'google-token-health': 'color-emerald',
  'db-maintenance': 'color-blue',
};

export function getJobIcon(id: string): string {
  return JOB_ICONS[id] ?? 'pi pi-cog';
}

export function getJobColor(id: string): string {
  return JOB_COLORS[id] ?? 'color-blue';
}
