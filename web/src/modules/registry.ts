import { lazy, type ComponentType, type LazyExoticComponent } from 'react';

/**
 * The web side of each module. This is the only shared file a new module touches: add one entry.
 * Each entry is loaded on demand, so a user never downloads a module they cannot open; the launcher
 * itself comes from the server (/api/portal/me), never from this list.
 */
export interface WebModule {
  /** The module's pages, mounted under /<key>/*. */
  Routes: LazyExoticComponent<ComponentType>;
  /** Optional summary card on Home, shown only to users who can open the module. */
  HomeWidget?: LazyExoticComponent<ComponentType>;
}

export const webModules: Record<string, WebModule> = {
  monitoring: {
    Routes: lazy(() => import('./monitoring/index')),
    HomeWidget: lazy(() => import('./monitoring/HomeWidget')),
  },
  checksheets: {
    Routes: lazy(() => import('./checksheets/index')),
  },
  sample: {
    Routes: lazy(() => import('./sample/index')),
    HomeWidget: lazy(() => import('./sample/HomeWidget')),
  },
};
