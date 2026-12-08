import { useTranslation } from 'react-i18next';
import type { FloorMachine, LampSignal, MachineState } from '../../api/types';
import { elapsed } from '../../util/format';

/** Whether the lamp giving this signal is lit. The state keeps one channel per signal, whatever the lamp's colour. */
export function signalState(s: MachineState, signal: LampSignal): { on: boolean; blinking: boolean } {
  switch (signal) {
    case 'stopped': return { on: s.redOn, blinking: s.redBlinking };
    case 'warning': return { on: s.yellowOn, blinking: s.yellowBlinking };
    default: return { on: s.greenOn, blinking: s.greenBlinking };
  }
}

/**
 * One machine as a digital tower lamp: the machine's own lamps, top first, in their
 * own colours. Only a lit lamp glows, and the timer shows how long the machine has
 * been in its current state.
 */
export function TowerTile({ machine, nowMs, compact }: { machine: FloorMachine; nowMs: number; compact?: boolean }) {
  const { t } = useTranslation();
  const s = machine.state;
  const offline = s.status === 'offline';
  const lamps = [...machine.lamps].sort((a, b) => a.position - b.position);

  return (
    <div className={`tile tile-${s.status}${compact ? ' compact' : ''}`} title={`${machine.displayName} · ${t(`status.${s.status}`)}`}>
      <div className="tower" aria-hidden="true">
        {lamps.map((l) => {
          const { on, blinking } = signalState(s, l.signal);
          const lit = !offline && on;
          return <i key={l.position} className={`lamp lamp-${l.color} sig-${l.signal}${lit ? ' on' : ''}${lit && blinking ? ' blink' : ''}`} />;
        })}
        <u />
      </div>
      <b className="tile-name">{machine.displayName}</b>
      <span className="tile-pill">{t(`status.short.${s.status}`)}</span>
      <small className="tile-time">{elapsed(s.statusSinceUtc, nowMs)}</small>
    </div>
  );
}

export function StatusPill({ status }: { status: string }) {
  const { t } = useTranslation();
  return <span className={`pill pill-${status}`}>{t(`status.${status}`, { defaultValue: status })}</span>;
}
