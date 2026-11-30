// Session + white-label settings, bootstrapped from the API.
import { appUrl } from '../lib/basePath';
import { createContext, useContext, useEffect, useMemo } from 'react';
import type { ReactNode } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints } from '../lib/api';
import { qk } from '../lib/queries';
import type { AppSettings, Organisation, SessionUser } from '../lib/types';

export type AuthState =
  | { status: 'loading' }
  | { status: 'signedOut' }
  | { status: 'error'; message: string }
  | { status: 'signedIn'; user: SessionUser; organisation: Organisation };

const DEFAULT_SETTINGS: AppSettings = {
  systemName: 'QueryTree',
  systemLogo: null,
  extraCss: null,
  allowAdvancedQuery: true,
};

interface AppContextValue {
  auth: AuthState;
  settings: AppSettings;
  /** Re-reads the session (after login/register) and clears all cached data. */
  sessionChanged: () => Promise<void>;
}

const AppContext = createContext<AppContextValue | null>(null);

export const SESSION_KEY = qk.session;

export function AppProvider({ children }: { children: ReactNode }) {
  const qc = useQueryClient();

  const session = useQuery({
    queryKey: SESSION_KEY,
    queryFn: async () => {
      try {
        return await endpoints.session();
      } catch (e) {
        // 401 is the normal signed-out answer, not an error.
        if (e instanceof ApiError && e.status === 401) return null;
        throw e;
      }
    },
    retry: 1,
    staleTime: 5 * 60_000,
  });

  const settingsQuery = useQuery({
    queryKey: qk.settings,
    queryFn: endpoints.settings,
    staleTime: Infinity,
    retry: 1,
  });

  const auth: AuthState = session.isPending
    ? { status: 'loading' }
    : session.isError
      ? { status: 'error', message: session.error.message }
      : session.data
        ? { status: 'signedIn', user: session.data.user, organisation: session.data.organisation }
        : { status: 'signedOut' };

  const settings = settingsQuery.data ?? DEFAULT_SETTINGS;

  const value = useMemo<AppContextValue>(
    () => ({
      auth,
      settings,
      sessionChanged: async () => {
        // Everything else cached belongs to the previous identity.
        qc.removeQueries({ predicate: (q) => q.queryKey[0] !== qk.settings[0] && q.queryKey[0] !== SESSION_KEY[0] });
        await qc.refetchQueries({ queryKey: SESSION_KEY });
      },
    }),
    // auth is derived from session.*; its identity changes only when they do.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [session.data, session.isPending, session.isError, settings, qc]
  );

  return <AppContext.Provider value={value}>{children}</AppContext.Provider>;
}

export function useApp(): AppContextValue {
  const ctx = useContext(AppContext);
  if (!ctx) throw new Error('useApp must be used inside <AppProvider>');
  return ctx;
}

/** Signed-in user + organisation (only call inside authenticated routes). */
export function useSession() {
  const { auth } = useApp();
  if (auth.status !== 'signedIn') throw new Error('useSession used outside an authenticated route');
  return auth;
}

/**
 * Applies white-label settings globally. `Customization:ExtraCSS` is the URL of a stylesheet
 * (as in the legacy UI and docs/customizing.md), loaded after the app's own CSS.
 */
export function useBranding() {
  const { settings } = useApp();

  useEffect(() => {
    let el = document.getElementById('qt-extra-css') as HTMLLinkElement | null;
    if (!settings.extraCss) {
      el?.remove();
      return;
    }
    if (!el) {
      el = document.createElement('link');
      el.id = 'qt-extra-css';
      el.rel = 'stylesheet';
      document.head.appendChild(el);
    }
    el.href = appUrl(settings.extraCss);
  }, [settings.extraCss]);
}

/** Sets the browser tab title as "<page> — <system name>". */
export function usePageTitle(title: string | undefined) {
  const { settings } = useApp();
  useEffect(() => {
    document.title = title ? `${title} — ${settings.systemName}` : settings.systemName;
  }, [title, settings.systemName]);
}
