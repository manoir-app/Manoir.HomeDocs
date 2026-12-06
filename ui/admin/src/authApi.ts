import { withBase } from './basePath';

/**
 * The administrator is a Manoir user: the Core signs users in and out (cookie shared on the same origin).
 * HomeDocs only reads who is signed in.
 */
export type AuthFailure = 'forbidden' | 'unavailable';

export class AuthError extends Error {
  constructor(public readonly reason: AuthFailure) {
    super(reason);
  }
}

/** Where a visitor without a session signs in: the Core administration, at the root of the origin. */
export const CORE_LOGIN_PATH = '/';
const CORE_LOGOUT_PATH = '/platform/api/core/auth/users/logout';

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

/** The signed-in user name, or null when there is no session. */
export async function getSession(): Promise<string | null> {
  let response: Response;
  try {
    response = await fetch(withBase('/api/admin/auth/session'), {
      cache: 'no-store',
      credentials: 'same-origin',
    });
  } catch {
    throw new AuthError('unavailable');
  }
  if (response.status === 401) return null;
  if (response.status === 403) throw new AuthError('forbidden');
  if (!response.ok) throw new AuthError('unavailable');
  const data: unknown = await response.json();
  if (!isObject(data) || typeof data.userName !== 'string' || !data.userName) {
    throw new AuthError('unavailable');
  }
  return data.userName;
}

export async function logout(): Promise<void> {
  let response: Response;
  try {
    response = await fetch(CORE_LOGOUT_PATH, {
      method: 'POST',
      cache: 'no-store',
      credentials: 'same-origin',
    });
  } catch {
    throw new AuthError('unavailable');
  }
  // A session that is already gone is as good as a sign-out.
  if (!response.ok && response.status !== 401) {
    throw new AuthError('unavailable');
  }
}
