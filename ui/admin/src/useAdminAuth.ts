import { useCallback, useEffect, useRef, useState } from 'react';
import * as api from './authApi';
import type { AuthFailure } from './authApi';

type Phase = 'loading' | 'authenticated' | 'error';

interface AuthState {
  phase: Phase;
  userName?: string;
  notice?: AuthFailure;
  busy: boolean;
}

function failure(error: unknown): AuthFailure {
  return error instanceof api.AuthError ? error.reason : 'unavailable';
}

/** Without a session the browser goes to the Core to sign in; there is no sign-in screen here. */
function goToCoreLogin() {
  window.location.assign(api.CORE_LOGIN_PATH);
}

export function useAdminAuth() {
  const [state, setState] = useState<AuthState>({
    phase: 'loading',
    busy: false,
  });
  const revision = useRef(0);

  const load = useCallback(async () => {
    const requestId = ++revision.current;
    try {
      const userName = await api.getSession();
      if (requestId !== revision.current) return;
      if (userName === null) {
        goToCoreLogin();
        return;
      }
      setState({ phase: 'authenticated', userName, busy: false });
    } catch (error) {
      if (requestId !== revision.current) return;
      setState({ phase: 'error', notice: failure(error), busy: false });
    }
  }, []);

  const refresh = useCallback(() => {
    setState({ phase: 'loading', busy: false });
    void load();
  }, [load]);

  useEffect(() => {
    const activeRevision = revision;
    let active = true;
    queueMicrotask(() => {
      if (active) void load();
    });
    return () => {
      active = false;
      activeRevision.current++;
    };
  }, [load]);

  const signOut = async () => {
    if (state.busy) return;
    setState((current) => ({ ...current, busy: true }));
    try {
      await api.logout();
      goToCoreLogin();
    } catch (error) {
      setState((current) => ({
        ...current,
        busy: false,
        notice: failure(error),
      }));
    }
  };

  return { state, refresh, signOut };
}
