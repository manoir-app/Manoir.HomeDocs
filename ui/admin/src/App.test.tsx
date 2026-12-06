import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App } from './App';
import { browserLanguage } from './translations';


function respond(status: number, body?: object): Response {
  return new Response(body ? JSON.stringify(body) : null, {
    status,
    headers: body ? { 'Content-Type': 'application/json' } : {},
  });
}

describe('administration', () => {
  beforeEach(() => {
    vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr-FR']);
    window.history.replaceState(null, '', '/admin/');
  });

  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('uses the first supported browser language and falls back to French', () => {
    vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['de-DE', 'en-GB']);
    expect(browserLanguage()).toBe('en');
    vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['de-DE', 'es-ES']);
    expect(browserLanguage()).toBe('fr');
  });

  it('prefers the saved language over the browser after signing in', async () => {
    vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr-FR']);
    window.history.replaceState(null, '', '/admin/settings/preferences');
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: string) => {
        if (input.endsWith('/status'))
          return respond(200, { isInitialized: true });
        if (input.endsWith('/session'))
          return respond(200, { userName: 'admin' });
        if (input.endsWith('/settings/'))
          return respond(200, {
            userName: 'admin',
            pinConfigured: false,
            language: 'en',
          });
        throw new Error(`Unexpected request: ${input}`);
      }),
    );
    render(<App />);

    await screen.findByRole('heading', { name: 'UI preferences' });
    await waitFor(() => expect(document.documentElement.lang).toBe('en'));
    expect(screen.getByRole('button', { name: 'EN' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
  });

  it('installs demo content only after an explicit administrator action', async () => {
    const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
      if (input.endsWith('/status'))
        return respond(200, { isInitialized: true });
      if (input.endsWith('/session'))
        return respond(200, { userName: 'admin' });
      if (input.endsWith('/settings/'))
        return respond(200, {
          userName: 'admin',
          pinConfigured: false,
          language: 'fr',
        });
      if (input.endsWith('/antiforgery'))
        return respond(200, { token: 'demo-token' });
      if (input.endsWith('/demo/install')) {
        expect(init?.method).toBe('POST');
        expect(init?.headers).toHaveProperty('X-CSRF-TOKEN', 'demo-token');
        return respond(200, { status: 'installed' });
      }
      throw new Error(`Unexpected request: ${input}`);
    });
    vi.stubGlobal('fetch', fetchMock);
    render(<App />);

    await screen.findByRole('heading', { name: 'Administration' });
    expect(fetchMock).not.toHaveBeenCalledWith(
      '/api/admin/demo/install',
      expect.anything(),
    );

    fireEvent.click(
      screen.getByRole('button', { name: 'Installer les données fictives' }),
    );
    expect(
      await screen.findByText('Les contenus fictifs sont installés.'),
    ).toBeVisible();
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/admin/demo/install',
      expect.objectContaining({ method: 'POST' }),
    );
  });

  it('sends visitors without a session to the Core to sign in', async () => {
    const assign = vi.fn();
    vi.stubGlobal('location', { ...window.location, assign });
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: string) => {
        if (input.endsWith('/session')) return respond(401);
        throw new Error(`Unexpected request: ${input}`);
      }),
    );
    render(<App />);

    await waitFor(() => expect(assign).toHaveBeenCalledWith('/'));
  });

  it('signs out through the Core and goes back to its sign-in', async () => {
    const assign = vi.fn();
    vi.stubGlobal('location', { ...window.location, assign });
    const fetchMock = vi.fn(async (input: string) => {
      if (input.endsWith('/session'))
        return respond(200, { userName: 'admin' });
      if (input.endsWith('/settings/'))
        return respond(200, { pinConfigured: false, language: 'fr' });
      if (input.endsWith('/auth/users/logout')) return respond(204);
      throw new Error(`Unexpected request: ${input}`);
    });
    vi.stubGlobal('fetch', fetchMock);
    render(<App />);

    await screen.findByRole('heading', { name: 'Administration' });
    expect(screen.getByText('Compte connecté : admin')).toBeVisible();
    fireEvent.click(
      screen.getAllByRole('button', { name: 'Se déconnecter' })[0],
    );
    await waitFor(() => expect(assign).toHaveBeenCalledWith('/'));
    expect(fetchMock).toHaveBeenCalledWith(
      '/platform/api/core/auth/users/logout',
      expect.objectContaining({ method: 'POST' }),
    );
  });

  it('says so when the account has no access to the manual', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => respond(403)),
    );
    render(<App />);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      "Votre compte n'a pas accès",
    );
  });

  it('offers retry when the API is unavailable', async () => {
    const fetchMock = vi
      .fn()
      .mockRejectedValueOnce(new Error('offline'))
      .mockResolvedValue(respond(200, { userName: 'admin' }));
    vi.stubGlobal('fetch', fetchMock);
    render(<App />);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Le service est indisponible',
    );
    fireEvent.click(screen.getByRole('button', { name: 'Réessayer' }));
    await screen.findByRole('heading', { name: 'Administration' });
  });

  it('saves the interface language and the PIN from settings', async () => {
    const settings = { pinConfigured: false, language: 'fr' };
    const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
      if (input.endsWith('/session'))
        return respond(200, { userName: 'admin' });
      if (input.endsWith('/settings/')) return respond(200, settings);
      if (input.endsWith('/antiforgery'))
        return respond(200, { token: 'settings-token' });
      if (input.endsWith('/settings/language')) {
        settings.language = JSON.parse(String(init?.body)).language;
        return respond(204);
      }
      if (input.endsWith('/settings/pin')) {
        const body = JSON.parse(String(init?.body));
        expect(body).toEqual({ pin: '012345' });
        settings.pinConfigured = true;
        return respond(204);
      }
      throw new Error(`Unexpected request: ${input}`);
    });
    vi.stubGlobal('fetch', fetchMock);
    const { container } = render(<App />);

    await screen.findByRole('heading', { name: 'Administration' });
    await waitFor(() =>
      expect(fetchMock).toHaveBeenCalledWith(
        '/api/admin/settings/',
        expect.objectContaining({ credentials: 'same-origin' }),
      ),
    );
    fireEvent.click(
      screen.getByRole('button', { name: 'Ouvrir les paramètres' }),
    );
    await screen.findByRole('heading', { name: 'Préférences UI' });
    fireEvent.click(screen.getByRole('button', { name: 'EN' }));
    await waitFor(() => expect(document.documentElement.lang).toBe('en'));

    fireEvent.click(screen.getByRole('button', { name: 'Security' }));
    await screen.findByRole('heading', { name: 'Shared PIN' });
    const field = (id: string) =>
      container.querySelector<HTMLInputElement>(`#${id}`)!;
    fireEvent.change(field('settings-pin'), { target: { value: '012345' } });
    fireEvent.change(field('settings-confirm-pin'), {
      target: { value: '012345' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Save PIN' }));
    await waitFor(() =>
      expect(screen.getByText('A PIN is configured.')).toBeVisible(),
    );
    expect(field('settings-pin')).toHaveValue('');
  });

  it('creates, previews, publishes and edits a Markdown page', async () => {
    let created = false;
    const page = {
      id: '8e533d54-19a2-4a14-8a01-d55f19bd2ccb',
      title: 'Cuisine',
      slug: 'cuisine',
      category: 'piece',
      contexts: ['invites'],
      requiresAuthentication: false,
      isPublished: false,
      markdown: '# Cuisine',
      revision: 1,
    };
    const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
      if (input.endsWith('/status'))
        return respond(200, { isInitialized: true });
      if (input.endsWith('/session'))
        return respond(200, { userName: 'admin' });
      if (input.endsWith('/settings/'))
        return respond(200, {
          userName: 'admin',
          pinConfigured: false,
          language: 'fr',
        });
      if (input.endsWith('/contexts/'))
        return respond(200, [
          { id: 'invites', name: 'Invités', rootNodeId: null },
        ]);
      if (input.endsWith('/tree/')) return respond(200, []);
      if (input.endsWith('/pages/') && (!init || init.method === undefined))
        return respond(200, created ? [page] : []);
      if (input.endsWith('/antiforgery'))
        return respond(200, { token: 'content-token' });
      if (input.endsWith('/pages/') && init?.method === 'POST') {
        created = true;
        const request = JSON.parse(String(init.body));
        expect(request.placement.parentNodeId).toBeNull();
        Object.assign(page, request.page);
        return respond(201, { id: page.id });
      }
      if (
        input.endsWith(`/pages/${page.id}`) &&
        (!init || init.method === undefined)
      )
        return respond(200, page);
      if (input.endsWith(`/pages/${page.id}/publication`)) {
        page.isPublished = JSON.parse(String(init?.body)).isPublished;
        page.revision++;
        return respond(204);
      }
      if (input.endsWith(`/pages/${page.id}`) && init?.method === 'PUT') {
        Object.assign(page, JSON.parse(String(init.body)).page);
        page.revision++;
        return respond(204);
      }
      throw new Error(`Unexpected request: ${input} ${init?.method ?? 'GET'}`);
    });
    vi.stubGlobal('fetch', fetchMock);
    const { container } = render(<App />);

    await screen.findByRole('heading', { name: 'Administration' });
    await waitFor(() =>
      expect(fetchMock).toHaveBeenCalledWith(
        '/api/admin/settings/',
        expect.objectContaining({ credentials: 'same-origin' }),
      ),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Gérer les contenus' }));
    await screen.findByText('Aucune page pour le moment.');
    fireEvent.click(screen.getByRole('button', { name: 'Créer une page' }));
    await screen.findByRole('heading', { name: 'Créer une page' });
    fireEvent.change(screen.getByLabelText(/^Titre/), {
      target: { value: 'Cuisine' },
    });
    fireEvent.change(screen.getByLabelText(/^Slug/), {
      target: { value: 'cuisine' },
    });
    fireEvent.click(screen.getByLabelText('Invités (invites)'));
    fireEvent.change(screen.getByLabelText('Emplacement'), {
      target: { value: 'root' },
    });

    expect(
      screen.getByRole('textbox', { name: 'Éditeur Markdown' }),
    ).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Aperçu' }));
    await screen.findByRole('heading', { name: 'Aperçu' });
    expect(container.querySelector('.markdown-preview')).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Contenu Markdown' }));
    fireEvent.click(screen.getByRole('button', { name: 'Enregistrer' }));

    await screen.findByRole('heading', { name: 'Modifier la page' });
    fireEvent.click(screen.getByRole('button', { name: 'Publier' }));
    expect(await screen.findByText(/Page publiée/)).toBeVisible();
    expect(page.isPublished).toBe(true);

    fireEvent.change(screen.getByLabelText(/^Titre/), {
      target: { value: 'Cuisine mise à jour' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Enregistrer' }));
    await screen.findByText('Page enregistrée.');
    expect(page.title).toBe('Cuisine mise à jour');
    expect(page.isPublished).toBe(true);

    fireEvent.click(screen.getByRole('button', { name: 'Pages' }));
    expect(await screen.findByText('Cuisine mise à jour')).toBeVisible();
    expect(screen.getByText('Publiée')).toBeVisible();
  });

  it('creates direct page links and reorders tree nodes with keyboard controls', async () => {
    const pages = [
      { id: 'page-a', title: 'Pièce A', slug: 'piece-a' },
      { id: 'page-b', title: 'Pièce B', slug: 'piece-b' },
    ];
    const nodes = [
      {
        id: 'node-a',
        parentNodeId: null,
        pageId: pages[0].id,
        title: pages[0].title,
        slug: pages[0].slug,
        isLink: false,
        position: 0,
      },
      {
        id: 'node-b',
        parentNodeId: null,
        pageId: pages[1].id,
        title: pages[1].title,
        slug: pages[1].slug,
        isLink: false,
        position: 1,
      },
    ];
    const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
      if (input.endsWith('/status'))
        return respond(200, { isInitialized: true });
      if (input.endsWith('/session'))
        return respond(200, { userName: 'admin' });
      if (input.endsWith('/settings/'))
        return respond(200, {
          userName: 'admin',
          pinConfigured: false,
          language: 'fr',
        });
      if (input.endsWith('/pages/') && (!init || init.method === undefined))
        return respond(
          200,
          pages.map((page) => ({
            ...page,
            category: 'piece',
            contexts: [],
            requiresAuthentication: false,
            isPublished: true,
            markdown: `# ${page.title}`,
            revision: 1,
          })),
        );
      if (input.endsWith('/tree/')) return respond(200, nodes);
      if (input.endsWith('/antiforgery'))
        return respond(200, { token: 'tree-token' });
      if (input.endsWith('/tree/links') && init?.method === 'POST') {
        const request = JSON.parse(String(init.body));
        const target = pages.find((page) => page.id === request.pageId)!;
        nodes.push({
          id: 'link-a',
          parentNodeId: request.parentNodeId,
          pageId: target.id,
          title: target.title,
          slug: target.slug,
          isLink: true,
          position: nodes.filter(
            (node) => node.parentNodeId === request.parentNodeId,
          ).length,
        });
        return respond(204);
      }
      if (input.includes('/tree/nodes/') && init?.method === 'PUT') {
        const nodeId = input.split('/').pop()!;
        const node = nodes.find((item) => item.id === nodeId)!;
        const request = JSON.parse(String(init.body));
        node.parentNodeId = request.parentNodeId;
        node.position = request.position;
        return respond(204);
      }
      throw new Error(`Unexpected request: ${input} ${init?.method ?? 'GET'}`);
    });
    vi.stubGlobal('fetch', fetchMock);
    const { container } = render(<App />);

    await screen.findByRole('heading', { name: 'Administration' });
    fireEvent.click(
      screen.getByRole('button', { name: 'Gérer l’arborescence' }),
    );
    await screen.findByRole('tree');
    fireEvent.click(screen.getByRole('button', { name: 'Monter: Pièce B' }));
    await waitFor(() =>
      expect(nodes.find((node) => node.id === 'node-b')?.position).toBe(0),
    );
    fireEvent.click(
      screen.getByRole('button', { name: 'Rendre sous-page: Pièce B' }),
    );
    await waitFor(() =>
      expect(nodes.find((node) => node.id === 'node-b')?.parentNodeId).toBe(
        'node-a',
      ),
    );
    fireEvent.click(
      screen.getByRole('button', { name: 'Remonter d’un niveau: Pièce B' }),
    );
    await waitFor(() =>
      expect(
        nodes.find((node) => node.id === 'node-b')?.parentNodeId,
      ).toBeNull(),
    );

    fireEvent.change(screen.getByLabelText('Page cible'), {
      target: { value: 'page-a' },
    });
    const selects = container.querySelectorAll('select');
    fireEvent.change(selects[1], { target: { value: 'root' } });
    fireEvent.click(
      screen.getByRole('button', { name: 'Créer un lien vers une page' }),
    );
    await waitFor(() =>
      expect(
        nodes.some((node) => node.isLink && node.pageId === 'page-a'),
      ).toBe(true),
    );
    expect(await screen.findByText('Lien vers cette page')).toBeVisible();
    expect(container.querySelectorAll('.page-tree-form')).toHaveLength(1);
  });

  it('starts with no seeded contexts and allows a rootless context', async () => {
    const contexts: { id: string; name: string; rootNodeId: string | null }[] =
      [];
    const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
      if (input.endsWith('/status'))
        return respond(200, { isInitialized: true });
      if (input.endsWith('/session'))
        return respond(200, { userName: 'admin' });
      if (input.endsWith('/settings/'))
        return respond(200, {
          userName: 'admin',
          pinConfigured: false,
          language: 'fr',
        });
      if (input.endsWith('/contexts/') && (!init || init.method === undefined))
        return respond(200, contexts);
      if (input.endsWith('/tree/')) return respond(200, []);
      if (input.endsWith('/antiforgery'))
        return respond(200, { token: 'contexts-token' });
      if (input.endsWith('/contexts/') && init?.method === 'POST') {
        contexts.push(JSON.parse(String(init.body)));
        return respond(201, { id: contexts[0].id });
      }
      throw new Error(`Unexpected request: ${input} ${init?.method ?? 'GET'}`);
    });
    vi.stubGlobal('fetch', fetchMock);
    render(<App />);

    await screen.findByRole('heading', { name: 'Administration' });
    fireEvent.click(
      screen.getByRole('button', { name: 'Gérer les contextes' }),
    );
    await screen.findByText('Aucun contexte n’a encore été créé.');
    fireEvent.click(screen.getByRole('button', { name: 'Créer un contexte' }));
    fireEvent.change(screen.getByLabelText(/^Identifiant stable/), {
      target: { value: 'invites' },
    });
    fireEvent.change(screen.getByLabelText(/^Nom du contexte/), {
      target: { value: 'Invités' },
    });
    expect(screen.getByLabelText('Racine de navigation')).toHaveValue('');
    fireEvent.click(screen.getByRole('button', { name: 'Enregistrer' }));

    expect(await screen.findByText('Contexte enregistré.')).toBeVisible();
    expect(screen.getByRole('button', { name: /Invités/ })).toBeVisible();
    expect(contexts).toEqual([
      { id: 'invites', name: 'Invités', rootNodeId: null },
    ]);
  });
});
