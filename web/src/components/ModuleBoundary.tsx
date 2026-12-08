import { Component, Suspense, type ReactNode } from 'react';

interface State { failed: boolean }

/** Keeps one module's failure (a chunk that will not load, a rendering error) from taking down the portal. */
export class ModuleBoundary extends Component<{ name: string; children: ReactNode; compact?: boolean }, State> {
  state: State = { failed: false };

  static getDerivedStateFromError(): State { return { failed: true }; }

  render() {
    if (this.state.failed) {
      return (
        <div className={this.props.compact ? 'muted' : 'panel empty'} role="alert">
          {this.props.name} could not be loaded. Reload the page; if it keeps happening, tell your administrator.
        </div>
      );
    }
    return <Suspense fallback={<div className={this.props.compact ? 'muted' : 'boot'}>Loading…</div>}>{this.props.children}</Suspense>;
  }
}
