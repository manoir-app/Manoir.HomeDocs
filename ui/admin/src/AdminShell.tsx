import type { MouseEvent, ReactNode } from 'react';
import {
  DefaultAdminShell,
  DomainSwitcher,
  InlineTabs,
  SettingsDomainButton,
  SidebarNav,
  buildDomainSectionNavigation,
  useAdminNavigationDomain,
  useAdminNavigationDomains,
} from '@manoir-app/core-admin-ui-kit';
import type { AdminRoute } from './adminRoutes';
import { adminRoutePath } from './adminRoutes';
import type { TranslationKey } from './translations';

/** The application domain these pages are declared in (HomeDocsPluginDescriptorProvider): the "Maison" menu. */
export const HOME_DOMAIN_ID = 'home';

/**
 * Pages of the manual, in menu order. The paths are the ones declared in HomeDocsPluginDescriptorProvider and
 * manoir.plugin.yaml: keep the three in sync. This list is the menu when the Core cannot be reached.
 */
const localPages: {
  id: string;
  label: TranslationKey;
  route: NonNullable<AdminRoute>;
}[] = [
  { id: 'pages', label: 'menuPages', route: { type: 'content-list' } },
  { id: 'tree', label: 'menuTree', route: { type: 'tree' } },
  { id: 'contexts', label: 'menuContexts', route: { type: 'contexts' } },
  { id: 'media', label: 'menuMedia', route: { type: 'media' } },
  { id: 'appearance', label: 'menuAppearance', route: { type: 'appearance' } },
  {
    id: 'settings',
    label: 'menuSettings',
    route: { type: 'settings', page: 'preferences' },
  },
];

function sameSection(
  route: AdminRoute,
  candidate: NonNullable<AdminRoute>,
): boolean {
  if (!route) return false;
  if (route.type === 'content-new' || route.type === 'content-edit')
    return candidate.type === 'content-list';
  if (route.type === 'manual') return candidate.type === 'content-list';
  return route.type === candidate.type;
}

interface AdminShellProps {
  route: AdminRoute;
  translate: (key: TranslationKey) => string;
  onNavigate: (route: AdminRoute) => void;
  onSignOut: () => void;
  signOutBusy?: boolean;
  children: ReactNode;
}

/**
 * The authenticated frame of the administration. Its menu is the shared "Maison" menu merged by the Core from
 * every module of the domain, with the local list of pages as a fallback when the Core cannot be reached.
 */
export function AdminShell({
  route,
  translate: t,
  onNavigate,
  onSignOut,
  signOutBusy,
  children,
}: AdminShellProps) {
  const { domains } = useAdminNavigationDomains();
  const { sections, state } = useAdminNavigationDomain(HOME_DOMAIN_ID);

  const currentPath = adminRoutePath(route);
  const navigatePath = (path: string) => {
    // A path of this application becomes a route; the Core only publishes paths this application declared.
    const target = localPages.find(
      (page) => adminRoutePath(page.route) === path,
    );
    onNavigate(target ? target.route : null);
  };
  const domainMenu = buildDomainSectionNavigation(sections, {
    currentPath,
    modulePathPrefix: null,
    navigate: navigatePath,
  });
  const useCoreMenu = state === 'ready' && domainMenu.entries.length > 0;

  const localTabs = localPages.map((page) => ({
    id: page.id,
    label: t(page.label),
    href: adminRoutePath(page.route),
    onSelect: () => onNavigate(page.route),
  }));
  const activeLocalTab =
    localPages.find((page) => sameSection(route, page.route))?.id ?? '';

  const sidebarSections = useCoreMenu
    ? [{ id: 'sections', items: domainMenu.entries }]
    : [
        {
          id: 'sections',
          items: [
            {
              id: 'guide',
              label: t('menuGuide'),
              active: true,
              href: adminRoutePath(null),
              onClick: (event: MouseEvent<HTMLElement>) => {
                event.preventDefault();
                onNavigate(null);
              },
            },
          ],
        },
      ];
  const tabs = useCoreMenu
    ? domainMenu.tabs.map((tab) => ({
        id: tab.id,
        label: tab.label,
        href: tab.href,
        onSelect: tab.onClick ?? (() => undefined),
      }))
    : localTabs;
  const activeTabId = useCoreMenu
    ? (domainMenu.tabs.find((tab) => tab.active)?.id ?? '')
    : activeLocalTab;

  return (
    <DefaultAdminShell
      className="hd-admin-shell"
      contentPadding="compact"
      logoutLabel={signOutBusy ? t('signingIn') : t('signOut')}
      navigationAriaLabel={t('menuNavigation')}
      navigationItems={[]}
      onLogout={onSignOut}
      serverLabel={t('menuServer')}
      serverMeta=""
      serverName={t('app')}
      serverStatus=""
      sidebarBrand="MaNoir"
      sidebarEyebrow={t('admin')}
      sidebarNavigation={
        <SidebarNav
          aria-label={t('menuNavigation')}
          sections={sidebarSections}
        />
      }
      sidebarToggleLabel={t('menuToggle')}
      topBarActions={<SettingsDomainButton domains={domains} />}
      topBarBrand="MaNoir"
      topBarLogo="M"
      topBarNavigation={
        <DomainSwitcher activeDomainId={HOME_DOMAIN_ID} domains={domains} />
      }
      userLabel={t('signedIn')}
      userValue=""
    >
      {tabs.length > 1 ? (
        <div className="hd-section-tabs">
          <InlineTabs
            aria-label={t('menuGuide')}
            items={tabs}
            onValueChange={() => {}}
            value={activeTabId}
            variant="pill"
          />
        </div>
      ) : null}
      {children}
    </DefaultAdminShell>
  );
}
