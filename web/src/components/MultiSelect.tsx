import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

export interface Option { id: string; label: string; hint?: string }

/**
 * A dropdown of checkboxes. Nothing ticked means "all", the usual reading for a report
 * filter, so the button says "All machines" rather than listing every one.
 */
export function MultiSelect({ label, allLabel, options, selected, onChange, searchable }: {
  label: string;
  allLabel: string;
  options: Option[];
  selected: string[];
  onChange: (ids: string[]) => void;
  searchable?: boolean;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  const root = useRef<HTMLDivElement>(null);
  const listId = useId();

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => { if (!root.current?.contains(e.target as Node)) setOpen(false); };
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false); };
    document.addEventListener('mousedown', close);
    document.addEventListener('keydown', esc);
    return () => { document.removeEventListener('mousedown', close); document.removeEventListener('keydown', esc); };
  }, [open]);

  const shown = useMemo(() => {
    const q = query.trim().toLowerCase();
    return q ? options.filter((o) => o.label.toLowerCase().includes(q)) : options;
  }, [options, query]);

  const picked = options.filter((o) => selected.includes(o.id));
  const summary = picked.length === 0 || picked.length === options.length ? allLabel
    : picked.length <= 2 ? picked.map((o) => o.label).join(', ')
    : t('reports.filter.selected', { count: picked.length });

  const toggle = (id: string) => onChange(selected.includes(id) ? selected.filter((x) => x !== id) : [...selected, id]);

  return (
    <div className={`ms${open ? ' open' : ''}`} ref={root}>
      <button type="button" className={`ms-btn${picked.length > 0 && picked.length < options.length ? ' active' : ''}`}
        aria-haspopup="listbox" aria-expanded={open} aria-controls={listId} onClick={() => setOpen(!open)}>
        <small>{label}</small><span>{summary}</span><i aria-hidden="true">▾</i>
      </button>
      {open ? (
        <div className="ms-pop" id={listId} role="listbox" aria-multiselectable="true">
          {searchable && options.length > 8 ? (
            <input className="ms-search" autoFocus placeholder={t('reports.filter.search')} value={query} onChange={(e) => setQuery(e.target.value)} />
          ) : null}
          <div className="ms-actions">
            <button type="button" className="link" onClick={() => onChange(options.map((o) => o.id))}>{t('reports.filter.selectAll')}</button>
            <button type="button" className="link" onClick={() => onChange([])}>{t('reports.filter.clear')}</button>
          </div>
          <div className="ms-list">
            {shown.map((o) => (
              <label key={o.id} className="ms-item" role="option" aria-selected={selected.includes(o.id)}>
                <input type="checkbox" checked={selected.includes(o.id)} onChange={() => toggle(o.id)} />
                <span>{o.label}</span>{o.hint ? <small>{o.hint}</small> : null}
              </label>
            ))}
            {shown.length === 0 ? <div className="ms-empty">{t('app.none')}</div> : null}
          </div>
        </div>
      ) : null}
    </div>
  );
}
