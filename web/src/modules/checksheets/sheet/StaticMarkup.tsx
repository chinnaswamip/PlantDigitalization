import { Fragment, type ReactNode } from 'react';

const ALLOWED = new Set(['SPAN', 'B', 'SMALL', 'BR']);

/**
 * Renders the fixed label text of the paper-form drawings (paper.json: Hindi labels, ±, √, small print). Only a strict
 * whitelist is kept — span, b, small, br, with a class — everything else becomes plain text. Never used for user data.
 */
const cache = new Map<string, ReactNode[]>();

export function StaticMarkup({ html }: { html: string }) {
  let out = cache.get(html);
  if (!out) {
    out = /[<&]/.test(html) ? toReact(new DOMParser().parseFromString(`<!doctype html><body>${html}`, 'text/html').body.childNodes) : [html];
    cache.set(html, out);
  }
  return <>{out}</>;
}

function toReact(nodes: NodeListOf<ChildNode>): ReactNode[] {
  return [...nodes].map((n, i) => {
    if (n.nodeType === Node.TEXT_NODE) return <Fragment key={i}>{n.textContent}</Fragment>;
    if (n instanceof Element && ALLOWED.has(n.tagName)) {
      if (n.tagName === 'BR') return <br key={i} />;
      const cls = n.getAttribute('class') ?? undefined;
      const kids = toReact(n.childNodes);
      return n.tagName === 'B' ? <b key={i} className={cls}>{kids}</b> : n.tagName === 'SMALL' ? <small key={i} className={cls}>{kids}</small> : <span key={i} className={cls}>{kids}</span>;
    }
    return <Fragment key={i}>{n.textContent}</Fragment>;
  });
}
