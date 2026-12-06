declare global {
  interface Window {
    /** Injected by the server in the served index.html when the module is published under a prefix. */
    __MANOIR_ADMIN_UI_CONFIG__?: { publicBasePath?: string | null };
  }
}

/**
 * The public prefix this administration is published under ("/home-docs" once deployed behind the Manoir
 * gateway, empty at the root of the origin).
 */
export function publicBasePath(): string {
  const raw = window.__MANOIR_ADMIN_UI_CONFIG__?.publicBasePath?.trim();
  if (!raw || raw === '/') return '';
  return `/${raw.replace(/^\/+|\/+$/g, '')}`;
}

/** Places a rooted path of this application under the public prefix. */
export function withBase(path: string): string {
  return `${publicBasePath()}${path}`;
}

/** Removes the public prefix from a browser path, giving the path the application knows. */
export function stripBase(path: string): string {
  const base = publicBasePath();
  if (base && (path === base || path.startsWith(`${base}/`))) {
    return path.slice(base.length) || '/';
  }
  return path;
}
