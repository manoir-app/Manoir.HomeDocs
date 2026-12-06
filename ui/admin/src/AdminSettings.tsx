import { useState } from 'react';
import type { FormEvent } from 'react';
import { Button, Card, Field, TextField } from '@manoir-app/core-admin-ui-kit';
import type { AdminSettings } from './adminSettingsApi';
import type { SettingsFailure } from './adminSettingsApi';
import type { Language, TranslationKey } from './translations';

export type AdminSettingsPage =
  'preferences' | 'security' | 'homeAssistant' | 'otherIntegrations';

interface Props {
  page: AdminSettingsPage;
  settings: AdminSettings;
  language: Language;
  busy: boolean;
  error?: SettingsFailure;
  notice?: 'saved';
  translate: (key: TranslationKey) => string;
  onNavigate: (page: AdminSettingsPage) => void;
  onBack: () => void;
  onLanguageChange: (language: Language) => Promise<boolean>;
  onPinChange: (pin: string | null) => Promise<boolean>;
}

export function AdminSettings({
  page,
  settings,
  language,
  busy,
  error,
  notice,
  translate: t,
  onNavigate,
  onBack,
  onLanguageChange,
  onPinChange,
}: Props) {
  const pages: { id: AdminSettingsPage; label: TranslationKey }[] = [
    { id: 'preferences', label: 'uiPreferences' },
    { id: 'security', label: 'security' },
    { id: 'homeAssistant', label: 'homeAssistant' },
    { id: 'otherIntegrations', label: 'otherIntegrations' },
  ];

  return (
    <main className="mn-kit-theme settings-page">
      <header className="admin-home-header">
        <strong>{t('app')}</strong>
        <Button variant="secondary" onClick={onBack}>
          {t('backToAdmin')}
        </Button>
      </header>
      <div className="settings-layout">
        <nav className="settings-nav" aria-label={t('settings')}>
          <h1>{t('settings')}</h1>
          {pages.map((item) => (
            <button
              key={item.id}
              type="button"
              aria-current={page === item.id ? 'page' : undefined}
              onClick={() => onNavigate(item.id)}
            >
              {t(item.label)}
            </button>
          ))}
        </nav>
        <section className="settings-content" aria-live="polite">
          <h2>{t(pages.find((item) => item.id === page)!.label)}</h2>
          <p>{t('settingsDescription')}</p>
          {error && (
            <p className="auth-notice" role="alert">
              {t(settingsErrorKey(error))}
            </p>
          )}
          {notice && (
            <p className="auth-notice" role="status">
              {t('saved')}
            </p>
          )}
          {page === 'preferences' && (
            <Preferences
              language={language}
              busy={busy}
              t={t}
              onChange={onLanguageChange}
            />
          )}
          {page === 'security' && (
            <Security
              settings={settings}
              busy={busy}
              t={t}
              onPinChange={onPinChange}
            />
          )}
          {page === 'homeAssistant' && (
            <Card className="settings-card">
              <h3>{t('homeAssistant')}</h3>
              <p>{t('integrationDeferred')}</p>
              <p>{t('noSecretStored')}</p>
            </Card>
          )}
          {page === 'otherIntegrations' && (
            <Card className="settings-card">
              <h3>{t('otherIntegrations')}</h3>
              <p>{t('otherIntegrationDeferred')}</p>
            </Card>
          )}
        </section>
      </div>
    </main>
  );
}

function Preferences({
  language,
  busy,
  t,
  onChange,
}: {
  language: Language;
  busy: boolean;
  t: (key: TranslationKey) => string;
  onChange: (language: Language) => Promise<boolean>;
}) {
  return (
    <Card className="settings-card">
      <h3>{t('preferredLanguage')}</h3>
      <div
        className="language-picker"
        role="group"
        aria-label={t('preferredLanguage')}
      >
        {(['fr', 'en'] as const).map((value) => (
          <Button
            key={value}
            type="button"
            variant={language === value ? 'primary' : 'secondary'}
            aria-pressed={language === value}
            disabled={busy || language === value}
            onClick={() => void onChange(value)}
          >
            {value.toUpperCase()}
          </Button>
        ))}
      </div>
    </Card>
  );
}

function Security({
  settings,
  busy,
  t,
  onPinChange,
}: {
  settings: AdminSettings;
  busy: boolean;
  t: (key: TranslationKey) => string;
  onPinChange: Props['onPinChange'];
}) {
  const [pin, setPin] = useState('');
  const [confirmPin, setConfirmPin] = useState('');
  const [pinError, setPinError] = useState<'pinMismatch'>();

  const savePin = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (pin !== confirmPin) {
      setPinError('pinMismatch');
      return;
    }
    setPinError(undefined);
    void onPinChange(pin).then((success) => {
      if (success) {
        setPin('');
        setConfirmPin('');
      }
    });
  };

  const removePin = () => {
    setPinError(undefined);
    void onPinChange(null).then((success) => {
      if (success) {
        setPin('');
        setConfirmPin('');
      }
    });
  };

  return (
    <div className="settings-forms">
      <Card className="settings-card">
        <h3>{t('pinTitle')}</h3>
        <p>
          {t(settings.pinConfigured ? 'pinConfigured' : 'pinNotConfigured')}
        </p>
        <p>{t('pinDescription')}</p>
        <form className="auth-form" onSubmit={savePin}>
          <Field htmlFor="settings-pin" label={t('pin')} required>
            <TextField
              id="settings-pin"
              type="password"
              inputMode="numeric"
              pattern="[0-9]{6}"
              minLength={6}
              maxLength={6}
              autoComplete="new-password"
              required
              value={pin}
              onChange={(event) => setPin(event.target.value)}
            />
          </Field>
          <Field
            htmlFor="settings-confirm-pin"
            label={t('confirmPin')}
            required
          >
            <TextField
              id="settings-confirm-pin"
              type="password"
              inputMode="numeric"
              pattern="[0-9]{6}"
              minLength={6}
              maxLength={6}
              autoComplete="new-password"
              required
              value={confirmPin}
              onChange={(event) => setConfirmPin(event.target.value)}
            />
          </Field>
          {pinError && <p role="alert">{t(pinError)}</p>}
          <div className="settings-actions">
            <Button type="submit" disabled={busy}>
              {t('savePin')}
            </Button>
            {settings.pinConfigured && (
              <Button
                type="button"
                variant="secondary"
                disabled={busy}
                onClick={removePin}
              >
                {t('removePin')}
              </Button>
            )}
          </div>
        </form>
      </Card>
    </div>
  );
}

function settingsErrorKey(error: SettingsFailure): TranslationKey {
  if (error === 'invalid') return 'invalidSettings';
  if (error === 'sessionExpired') return 'sessionExpired';
  if (error === 'conflict') return 'settingsConflict';
  if (error === 'throttled') return 'settingsThrottled';
  return 'unavailable';
}
