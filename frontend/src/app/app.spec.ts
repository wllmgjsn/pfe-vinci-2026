import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { App } from './app';
import { routes } from './app.routes';

describe('Parcours du compte', () => {
  const email = 'client@example.com';
  const password = 'mot-de-passe';
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter(routes),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => http.verify());

  async function ouvrir(path: string, session?: { firstName: string; role: string }) {
    const fixture = TestBed.createComponent(App);
    await router.navigateByUrl(path);
    fixture.detectChanges();
    const verification = http.expectOne({ method: 'GET', url: '/api/auth/session' });
    if (session) {
      verification.flush(session);
    } else {
      verification.flush(null, { status: 401, statusText: 'Unauthorized' });
    }
    await Promise.resolve();
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    return { fixture, page, form: page.querySelector('form')! };
  }

  function remplir(form: HTMLFormElement, fields: Record<string, string>) {
    for (const [name, value] of Object.entries(fields)) {
      const input = form.elements.namedItem(name) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
  }

  function soumettre(form: HTMLFormElement, url: string) {
    form.dispatchEvent(new Event('submit', { cancelable: true }));
    return http.expectOne({ method: 'POST', url });
  }

  it('permet de passer d’un formulaire à l’autre depuis les liens sous les boutons', async () => {
    const { fixture, page } = await ouvrir('/connexion');

    page.querySelector<HTMLAnchorElement>('.account-switch a')!.click();
    await fixture.whenStable();
    expect(router.url).toBe('/inscription');

    page.querySelector<HTMLAnchorElement>('.account-switch a')!.click();
    await fixture.whenStable();
    expect(router.url).toBe('/connexion');
  });

  it('confirme la création puis affiche le refus si le même e-mail est réutilisé', async () => {
    const { fixture, page, form } = await ouvrir('/inscription');
    remplir(form, {
      firstName: 'Camille',
      lastName: 'Dupont',
      birthDate: '2000-01-01',
      address: 'Rue du Centre 1',
      email,
      password,
    });

    const creation = soumettre(form, '/api/auth/register');
    expect(creation.request.body.email).toBe(email);
    creation.flush({ id: 1, email, role: 'Client' }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Ton compte a bien été créé.');

    remplir(form, { password });
    soumettre(form, '/api/auth/register').flush(
      { error: 'Cette adresse e-mail est déjà utilisée.' },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    expect(page.querySelector('[role="status"].error')?.textContent).toContain(
      'Cette adresse e-mail est déjà utilisée.',
    );
  });

  it('refuse un mauvais mot de passe puis ouvre et ferme la session client', async () => {
    const { fixture, page, form } = await ouvrir('/');
    expect(router.url).toBe('/connexion');
    expect(Array.from(page.querySelectorAll('nav a'), (link) => link.getAttribute('href')))
      .toEqual(['/connexion', '/inscription']);

    remplir(form, { email, password: 'incorrect' });
    soumettre(form, '/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();
    expect(page.querySelector('[role="status"].error')?.textContent).toContain(
      'Adresse e-mail ou mot de passe incorrect.',
    );

    remplir(form, { password });
    const connexion = soumettre(form, '/api/auth/login');
    expect(connexion.request.body).toEqual({ email, password });
    connexion.flush({ firstName: 'Camille', role: 'Client' });
    await fixture.whenStable();
    expect(page.querySelector('h1')?.textContent).toContain('Bienvenue, Camille');
    expect(page.querySelector('header .account-name')?.textContent).toBe('Camille');
    expect(page.querySelector('header nav')).toBeNull();

    page.querySelector<HTMLButtonElement>('header .logout')!.click();
    http.expectOne({ method: 'POST', url: '/api/auth/logout' })
      .flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(router.url).toBe('/connexion');
    expect(page.querySelector('h1')?.textContent).toBe('Se connecter');
    expect(page.querySelector('header .account-name')).toBeNull();
    expect(page.querySelectorAll('header nav a')).toHaveLength(2);
  });

  it('affiche la session existante quand on ouvre directement la page d’inscription', async () => {
    const { page } = await ouvrir('/inscription', { firstName: 'Camille', role: 'Client' });
    expect(page.querySelector('header .account-name')?.textContent).toBe('Camille');
    expect(page.querySelector('header nav')).toBeNull();
  });
});
