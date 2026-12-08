import { useEffect, useRef, useState } from 'react';
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';
import type { MachineState } from '../../api/types';

export interface HubHandlers {
  onMachineState?: (state: MachineState) => void;
  onLayoutsChanged?: (plantId: string) => void;
  onMachinesChanged?: () => void;
  /** After a reconnect anything may have been missed, so the page refetches. */
  onResync?: () => void;
}

/**
 * One SignalR connection for the live board. Reconnects forever with back-off:
 * a wall tablet that sleeps or loses Wi-Fi must come back on its own.
 */
export function useMonitoringHub(handlers: HubHandlers, enabled = true) {
  const handlersRef = useRef(handlers);
  handlersRef.current = handlers;
  const [connected, setConnected] = useState(false);
  const connectionRef = useRef<HubConnection | null>(null);

  useEffect(() => {
    if (!enabled) return;
    const url = new URL('hubs/monitoring', document.baseURI).toString();
    const connection = new HubConnectionBuilder()
      .withUrl(url, { withCredentials: true })
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (ctx) => Math.min(30000, 1000 * 2 ** Math.min(ctx.previousRetryCount, 5)) })
      .configureLogging(LogLevel.Warning)
      .build();
    connectionRef.current = connection;

    connection.on('machineState', (s: MachineState) => handlersRef.current.onMachineState?.(s));
    connection.on('layoutsChanged', (plantId: string) => {
      handlersRef.current.onLayoutsChanged?.(plantId);
      void connection.invoke('Refresh').catch(() => undefined);
    });
    connection.on('machinesChanged', () => {
      handlersRef.current.onMachinesChanged?.();
      void connection.invoke('Refresh').catch(() => undefined);
    });
    connection.on('resync', () => handlersRef.current.onResync?.());
    connection.onreconnecting(() => setConnected(false));
    connection.onreconnected(() => { setConnected(true); handlersRef.current.onResync?.(); });
    connection.onclose(() => setConnected(false));

    let stopped = false;
    const start = async () => {
      while (!stopped && connection.state === HubConnectionState.Disconnected) {
        try {
          await connection.start();
          setConnected(true);
          handlersRef.current.onResync?.();
        } catch {
          await new Promise((r) => setTimeout(r, 5000));
        }
      }
    };
    void start();

    // A tablet waking from sleep: reconnect at once instead of waiting for the back-off.
    const onVisible = () => { if (document.visibilityState === 'visible' && connection.state === HubConnectionState.Disconnected) void start(); };
    document.addEventListener('visibilitychange', onVisible);

    return () => {
      stopped = true;
      document.removeEventListener('visibilitychange', onVisible);
      void connection.stop();
    };
  }, [enabled]);

  return { connected };
}
