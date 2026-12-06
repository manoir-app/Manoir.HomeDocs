import { afterEach, describe, expect, it } from 'vitest';
import { publicBasePath, stripBase, withBase } from './basePath';
import { adminRouteFromPath, adminRoutePath } from './adminRoutes';

function publishUnder(prefix: string | null | undefined) {
  window.__MANOIR_ADMIN_UI_CONFIG__ = { publicBasePath: prefix };
}

describe('public base path', () => {
  afterEach(() => {
    delete window.__MANOIR_ADMIN_UI_CONFIG__;
  });

  it('is empty at the root of the origin', () => {
    expect(publicBasePath()).toBe('');
    publishUnder(null);
    expect(publicBasePath()).toBe('');
    publishUnder('/');
    expect(withBase('/admin/pages')).toBe('/admin/pages');
  });

  it('prefixes and strips paths without doubling slashes', () => {
    publishUnder('home-docs/');
    expect(publicBasePath()).toBe('/home-docs');
    expect(withBase('/api/admin/tree/')).toBe('/home-docs/api/admin/tree/');
    expect(stripBase('/home-docs/admin/pages')).toBe('/admin/pages');
    expect(stripBase('/home-docs')).toBe('/');
    expect(stripBase('/home-docs-other/admin')).toBe('/home-docs-other/admin');
  });

  it('builds and reads admin routes under the prefix', () => {
    publishUnder('/home-docs');
    expect(adminRoutePath({ type: 'tree' })).toBe('/home-docs/admin/tree');
    expect(adminRoutePath(null)).toBe('/home-docs/admin/');
    expect(adminRouteFromPath('/home-docs/admin/tree')).toEqual({
      type: 'tree',
    });
    const id = '0f8fad5b-d9cb-469f-a165-70867728950e';
    expect(adminRouteFromPath(`/home-docs/admin/pages/${id}`)).toEqual({
      type: 'content-edit',
      id,
    });
  });
});
