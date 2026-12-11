import * as signalR from '@microsoft/signalr';

export interface ToastPayload {
  severity: 'success' | 'info' | 'warn' | 'error';
  summary: string;
  detail: string;
  life?: number;
}

type ToastTrigger = (toast: ToastPayload) => void;

let toastTrigger: ToastTrigger | null = null;
let connection: signalR.HubConnection | null = null;

export const registerToastTrigger = (trigger: ToastTrigger) => {
  toastTrigger = trigger;
};

export const showToast = (toast: ToastPayload) => {
  if (toastTrigger) {
    toastTrigger({
      ...toast,
      life: toast.life ?? 4000,
    });
  }
};

export const initSignalR = async () => {
  if (connection) return;

  // Vercel HTTP rewrites do not support WebSocket upgrades (they return 200 and spam console errors).
  // Use SSE/LongPolling over relative HTTPS proxy, while keeping WebSockets enabled on local dev HTTP.
  const isProxiedHttps = typeof window !== 'undefined' && window.location.protocol === 'https:';
  const transport = isProxiedHttps
    ? signalR.HttpTransportType.ServerSentEvents | signalR.HttpTransportType.LongPolling
    : signalR.HttpTransportType.WebSockets | signalR.HttpTransportType.ServerSentEvents | signalR.HttpTransportType.LongPolling;

  connection = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/notifications', {
      accessTokenFactory: () => localStorage.getItem('gopshub_token') || '',
      transport,
    })
    .withAutomaticReconnect([2000, 10000, 30000, 60000])
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  connection.serverTimeoutInMilliseconds = 60000;
  connection.keepAliveIntervalInMilliseconds = 15000;

  connection.on('ReceiveNotification', (data: { title: string; message: string; type: string }) => {
    const severity =
      data.type === 'critical' ? 'error' :
      data.type === 'warning' ? 'warn' :
      data.type === 'success' ? 'success' : 'info';

    showToast({
      severity,
      summary: data.title,
      detail: data.message,
      life: data.type === 'critical' ? undefined : 4000,
    });
  });

  try {
    await connection.start();
    console.log('[SignalR] Connected to NotificationHub');
  } catch (err) {
    console.warn('[SignalR] Initial connection failed (will retry automatically):', err);
  }
};
