import { stripBase, withBase } from './basePath';
import type { AdminSettingsPage } from './AdminSettings';

export type AdminRoute =
  | { type: 'settings'; page: AdminSettingsPage }
  | { type: 'content-list' }
  | { type: 'content-new' }
  | { type: 'content-edit'; id: string }
  | { type: 'tree' }
  | { type: 'contexts' }
  | { type: 'media' }
  | { type: 'appearance' }
  | { type: 'manual' }
  | null;

export function adminRouteFromPath(path: string): AdminRoute {
  const segments = stripBase(path).split('/');
  if (segments[2] === 'settings') {
    const page = segments[3];
    if (page === 'preferences') return { type: 'settings', page };
    if (page === 'security') return { type: 'settings', page };
    if (page === 'home-assistant')
      return { type: 'settings', page: 'homeAssistant' };
    if (page === 'integrations')
      return { type: 'settings', page: 'otherIntegrations' };
  }
  if (segments[2] === 'pages') {
    if (!segments[3]) return { type: 'content-list' };
    if (segments[3] === 'new') return { type: 'content-new' };
    if (
      /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(
        segments[3],
      )
    )
      return { type: 'content-edit', id: segments[3] };
  }
  if (segments[2] === 'tree') return { type: 'tree' };
  if (segments[2] === 'contexts') return { type: 'contexts' };
  if (segments[2] === 'media') return { type: 'media' };
  if (segments[2] === 'appearance') return { type: 'appearance' };
  if (segments[2] === 'manual') return { type: 'manual' };
  return null;
}

export function adminRoutePath(route: AdminRoute): string {
  if (!route) return withBase('/admin/');
  if (route.type === 'settings') {
    const page =
      route.page === 'homeAssistant'
        ? 'home-assistant'
        : route.page === 'otherIntegrations'
          ? 'integrations'
          : route.page;
    return withBase(`/admin/settings/${page}`);
  }
  if (route.type === 'content-list') return withBase('/admin/pages');
  if (route.type === 'content-new') return withBase('/admin/pages/new');
  if (route.type === 'content-edit')
    return withBase(`/admin/pages/${route.id}`);
  if (route.type === 'tree') return withBase('/admin/tree');
  if (route.type === 'contexts') return withBase('/admin/contexts');
  if (route.type === 'media') return withBase('/admin/media');
  if (route.type === 'appearance') return withBase('/admin/appearance');
  if (route.type === 'manual') return withBase('/admin/manual');
  return withBase('/admin/');
}
