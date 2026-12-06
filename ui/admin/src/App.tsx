import { useEffect, useState } from 'react';
import { withBase } from './basePath';
import { Button, Card } from '@manoir-app/core-admin-ui-kit';
import '@manoir-app/core-admin-ui-kit/styles.css';
import { browserLanguage, translate } from './translations';
import type { Language } from './translations';
import { AdminSettings } from './AdminSettings';
import { AdminShell } from './AdminShell';
import { adminRouteFromPath, adminRoutePath } from './adminRoutes';
import type { AdminRoute } from './adminRoutes';
import { AdminContent } from './AdminContent';
import { AdminPageTree } from './AdminPageTree';
import { AdminContexts } from './AdminContexts';
import { AdminAppearance } from './AdminAppearance';
import { AdminManual } from './AdminManual';
import { AdminMedia } from './AdminMedia';
import { useAdminSettings } from './useAdminSettings';
import { useAdminAuth } from './useAdminAuth';
import { DemoInstallError, installDemoData } from './adminDemoApi';
import './app.css';

export function App() {
  const [languageOverride, setLanguageOverride] =
    useState<Language>(browserLanguage);
  const { state, refresh, signOut } = useAdminAuth();
  const adminSettings = useAdminSettings(state.phase === 'authenticated');
  const [adminRoute, setAdminRoute] = useState<AdminRoute>(() =>
    adminRouteFromPath(window.location.pathname),
  );
  const [demoBusy, setDemoBusy] = useState(false);
  const [demoNotice, setDemoNotice] = useState<
    | 'installed'
    | 'alreadyInstalled'
    | 'conflict'
    | 'unavailable'
    | 'sessionExpired'
    | undefined
  >();
  const language = adminSettings.state.settings?.language ?? languageOverride;
  const t = (key: Parameters<typeof translate>[1]) => translate(language, key);
  const demoNoticeText =
    demoNotice === 'installed'
      ? t('demoInstalled')
      : demoNotice === 'alreadyInstalled'
        ? t('demoAlreadyInstalled')
        : demoNotice === 'conflict'
          ? t('demoConflict')
          : demoNotice === 'sessionExpired'
            ? t('demoSessionExpired')
            : demoNotice === 'unavailable'
              ? t('demoUnavailable')
              : undefined;

  useEffect(() => {
    document.documentElement.lang = language;
  }, [language]);

  useEffect(() => {
    const updatePage = () =>
      setAdminRoute(adminRouteFromPath(window.location.pathname));
    window.addEventListener('popstate', updatePage);
    return () => window.removeEventListener('popstate', updatePage);
  }, []);

  useEffect(() => {
    if (adminSettings.state.error === 'sessionExpired') {
      queueMicrotask(() => void refresh());
    }
  }, [adminSettings.state.error, refresh]);

  const navigateAdmin = (route: AdminRoute) => {
    const path = adminRoutePath(route);
    window.history.pushState(null, '', path);
    setAdminRoute(route);
  };

  const changeLanguage = async (value: Language) => {
    if (state.phase === 'authenticated') {
      if (adminSettings.state.settings)
        await adminSettings.changeLanguage(value);
    } else {
      setLanguageOverride(value);
    }
  };

  const installDemo = async () => {
    setDemoBusy(true);
    setDemoNotice(undefined);
    try {
      setDemoNotice(await installDemoData());
    } catch (error) {
      const notice =
        error instanceof DemoInstallError ? error.reason : 'unavailable';
      setDemoNotice(notice);
      if (notice === 'sessionExpired') queueMicrotask(() => void refresh());
    } finally {
      setDemoBusy(false);
    }
  };

  const languagePicker = (
    <div className="language-picker" role="group" aria-label={t('language')}>
      {(['fr', 'en'] as const).map((value) => (
        <button
          key={value}
          type="button"
          lang={value}
          aria-pressed={language === value}
          disabled={
            state.phase === 'authenticated' &&
            (!adminSettings.state.settings || adminSettings.state.busy)
          }
          onClick={() => void changeLanguage(value)}
        >
          {value.toUpperCase()}
        </button>
      ))}
    </div>
  );

  if (state.phase === 'loading') {
    return (
      <main className="mn-kit-theme admin-status" role="status">
        {t('loading')}
      </main>
    );
  }

  if (state.phase === 'error') {
    return (
      <main className="mn-kit-theme admin-status">
        <p role="alert">
          {t(state.notice === 'forbidden' ? 'noAccess' : 'unavailable')}
        </p>
        <Button onClick={() => void refresh()}>{t('retry')}</Button>
      </main>
    );
  }

  if (state.phase === 'authenticated') {
    const content = (() => {
      if (adminRoute?.type === 'settings' && adminSettings.state.settings) {
        return (
          <AdminSettings
            page={adminRoute.page}
            settings={adminSettings.state.settings}
            language={language}
            busy={adminSettings.state.busy}
            error={adminSettings.state.error}
            notice={adminSettings.state.notice}
            translate={t}
            onNavigate={(page) => navigateAdmin({ type: 'settings', page })}
            onBack={() => navigateAdmin(null)}
            onLanguageChange={adminSettings.changeLanguage}
            onPinChange={adminSettings.changePin}
          />
        );
      }
      if (
        adminRoute?.type === 'content-list' ||
        adminRoute?.type === 'content-new' ||
        adminRoute?.type === 'content-edit'
      ) {
        return (
          <AdminContent
            key={
              adminRoute.type === 'content-edit'
                ? adminRoute.id
                : adminRoute.type
            }
            route={adminRoute}
            translate={t}
            onNavigate={navigateAdmin}
            onSessionExpired={() => refresh()}
          />
        );
      }
      if (adminRoute?.type === 'tree') {
        return (
          <AdminPageTree
            translate={t}
            onNavigate={navigateAdmin}
            onSessionExpired={() => refresh()}
          />
        );
      }
      if (adminRoute?.type === 'contexts') {
        return (
          <AdminContexts
            translate={t}
            onNavigate={navigateAdmin}
            onSessionExpired={() => refresh()}
          />
        );
      }
      if (adminRoute?.type === 'media') {
        return (
          <AdminMedia
            translate={t}
            onNavigate={navigateAdmin}
            onSessionExpired={() => refresh()}
          />
        );
      }
      if (adminRoute?.type === 'manual') {
        return (
          <AdminManual
            translate={t}
            onNavigate={navigateAdmin}
            onSessionExpired={() => refresh()}
          />
        );
      }
      if (adminRoute?.type === 'appearance') {
        return (
          <AdminAppearance
            translate={t}
            onNavigate={navigateAdmin}
            onSessionExpired={() => refresh()}
          />
        );
      }
      if (adminRoute?.type === 'settings' && !adminSettings.state.settings) {
        return (
          <main className="mn-kit-theme admin-status" role="status">
            {adminSettings.state.error ? t('unavailable') : t('loading')}
            {adminSettings.state.error && (
              <Button onClick={() => void adminSettings.reload()}>
                {t('retry')}
              </Button>
            )}
          </main>
        );
      }
      return (
        <main className="mn-kit-theme admin-home">
          <header className="admin-home-header">
            <strong>{t('app')}</strong>
            {languagePicker}
          </header>
          <Card className="admin-home-content">
            <p>
              {t('signedIn')} : {state.userName}
            </p>
            <h1>{t('admin')}</h1>
            <p>{t('ready')}</p>
            {state.notice && <p role="alert">{t('unavailable')}</p>}
            <section className="demo-install">
              <h2>{t('demoData')}</h2>
              <p>{t('demoDescription')}</p>
              <Button disabled={demoBusy} onClick={() => void installDemo()}>
                {demoBusy ? t('demoInstalling') : t('installDemo')}
              </Button>
              {demoNotice && (
                <p
                  role={
                    demoNotice === 'installed' ||
                    demoNotice === 'alreadyInstalled'
                      ? 'status'
                      : 'alert'
                  }
                  aria-live="polite"
                >
                  {demoNoticeText}
                </p>
              )}
            </section>
            <Button
              variant="secondary"
              onClick={() =>
                navigateAdmin({ type: 'settings', page: 'preferences' })
              }
            >
              {t('openSettings')}
            </Button>
            <Button onClick={() => navigateAdmin({ type: 'manual' })}>
              {t('openManualEditor')}
            </Button>
            <Button
              variant="secondary"
              onClick={() => navigateAdmin({ type: 'content-list' })}
            >
              {t('openContent')}
            </Button>
            <Button
              variant="secondary"
              onClick={() => navigateAdmin({ type: 'tree' })}
            >
              {t('openTree')}
            </Button>
            <Button
              variant="secondary"
              onClick={() => navigateAdmin({ type: 'contexts' })}
            >
              {t('openContexts')}
            </Button>
            <Button
              variant="secondary"
              onClick={() => navigateAdmin({ type: 'media' })}
            >
              {t('openMedia')}
            </Button>
            <Button
              variant="secondary"
              onClick={() => window.open(withBase('/'), '_blank', 'noopener')}
            >
              {t('openManual')}
            </Button>
            <Button
              variant="secondary"
              onClick={() => navigateAdmin({ type: 'appearance' })}
            >
              {t('openAppearance')}
            </Button>
            <Button
              variant="secondary"
              disabled={state.busy}
              onClick={() => void signOut()}
            >
              {t('signOut')}
            </Button>
          </Card>
        </main>
      );
    })();
    return (
      <AdminShell
        route={adminRoute}
        translate={t}
        onNavigate={navigateAdmin}
        onSignOut={() => void signOut()}
        signOutBusy={state.busy}
      >
        {content}
      </AdminShell>
    );
  }

  return null;
}
