import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import type { LauncherModule } from '../api/types';
import { Icon } from './Icon';

/** Closes a popup on a click outside it or on Escape, and gives focus back to the button that opened it. */
export function usePopup() {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent | TouchEvent) => { if (root.current && !root.current.contains(e.target as Node)) setOpen(false); };
    const onKey = (e: globalThis.KeyboardEvent) => { if (e.key === 'Escape') { setOpen(false); button.current?.focus(); } };
    document.addEventListener('mousedown', onDown);
    document.addEventListener('touchstart', onDown);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDown);
      document.removeEventListener('touchstart', onDown);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  return { open, setOpen, root, button, close: () => setOpen(false) };
}

/**
 * The app launcher (grid icon, top right): one tile per module the server says this user may open, plus Home.
 * Keyboard: Enter/Space opens, arrows move between tiles, Escape closes and returns focus.
 */
export function Launcher({ modules, activeKey }: { modules: LauncherModule[]; activeKey: string | null }) {
  const { t } = useTranslation();
  const { open, setOpen, root, button, close } = usePopup();
  const grid = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (open) grid.current?.querySelector<HTMLAnchorElement>('a.app-tile.active, a.app-tile')?.focus();
  }, [open]);

  const onKey = (e: KeyboardEvent<HTMLDivElement>) => {
    const tiles = Array.from(grid.current?.querySelectorAll<HTMLAnchorElement>('a.app-tile') ?? []);
    const i = tiles.indexOf(document.activeElement as HTMLAnchorElement);
    if (i < 0) return;
    const cols = Math.max(1, Math.round((grid.current?.clientWidth ?? 300) / (tiles[0]?.offsetWidth || 100)));
    const move = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: cols, ArrowUp: -cols }[e.key];
    if (move === undefined) return;
    e.preventDefault();
    tiles[Math.min(tiles.length - 1, Math.max(0, i + move))]?.focus();
  };

  return (
    <div className="launcher" ref={root}>
      <button ref={button} type="button" className="icon-btn" aria-haspopup="dialog" aria-expanded={open}
        aria-label={t('portal.apps', 'Apps')} title={t('portal.apps', 'Apps')} onClick={() => setOpen(!open)}>
        <Icon name="grid" size={22} />
      </button>
      {open ? (
        <div className="popover launcher-pop" role="dialog" aria-label={t('portal.apps', 'Apps')}>
          <div className="launcher-grid" ref={grid} onKeyDown={onKey}>
            <Link to="/" className={`app-tile${activeKey === null ? ' active' : ''}`} onClick={close}>
              <span className="tile-icon"><Icon name="home" size={26} /></span>
              <span>{t('portal.home', 'Home')}</span>
            </Link>
            {modules.map((m) => (
              <Link key={m.key} to={m.route} className={`app-tile${activeKey === m.key ? ' active' : ''}`} onClick={close} title={m.description}>
                <span className="tile-icon"><Icon name={m.icon} size={26} /></span>
                <span>{m.displayName}</span>
              </Link>
            ))}
          </div>
          {modules.length === 0 ? <p className="muted launcher-empty">{t('portal.noModulesShort', 'No modules assigned to you yet.')}</p> : null}
        </div>
      ) : null}
    </div>
  );
}
