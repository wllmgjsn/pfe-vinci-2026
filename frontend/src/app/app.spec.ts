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
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => http.verify());

  async function ouvrir(path: string) {
    const fixture = TestBed.createComponent(App);
    await router.navigateByUrl(path);
    fixture.detectChanges();
    if (router.url === '/connexion') {
      http
        .expectOne({ method: 'GET', url: '/api/auth/session' })
        .flush(null, { status: 401, statusText: 'Unauthorized' });
    }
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
    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'Ton compte a bien été créé.',
    );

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

  it('réserve la création de profil client à l’équipe', async () => {
    const fixture = TestBed.createComponent(App);
    const aller = async (role: string) => {
      const navigation = router.navigateByUrl('/create-client-profile');
      await new Promise((resolve) => setTimeout(resolve));
      http.expectOne('/api/auth/session').flush({ firstName: 'Sam', role });
      await navigation;
    };

    await aller('Client');
    expect(router.url).toBe('/connexion');
    fixture.detectChanges();
    http.expectOne('/api/auth/session').flush(null, { status: 401, statusText: 'Unauthorized' });

    await aller('Student');
    expect(router.url).toBe('/create-client-profile');
    fixture.detectChanges();
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    const form = page.querySelector('form')!;
    remplir(form, { firstName: 'Camille', lastName: 'Dupont', email });

    const creation = soumettre(form, '/api/clients');
    expect(creation.request.body.birthDate).toBeNull();
    creation.flush(
      { id: 1, firstName: 'Camille', lastName: 'Dupont', email },
      { status: 201, statusText: 'Created' },
    );
    await fixture.whenStable();
    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'Profil de Camille Dupont créé.',
    );
  });

  it('refuse un mauvais mot de passe puis ouvre et ferme la session client', async () => {
    const { fixture, page, form } = await ouvrir('/');
    expect(router.url).toBe('/connexion');
    expect(Array.from(page.querySelectorAll('nav a'), (link) => link.getAttribute('href'))).toEqual(
      ['/formules', '/horaire', '/connexion', '/inscription'],
    );

    remplir(form, { email, password: 'incorrect' });
    soumettre(form, '/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();
    expect(page.querySelector('[role="status"].error')?.textContent).toContain(
      'Adresse e-mail ou mot de passe incorrect.',
    );

    remplir(form, { password });
    const connexion = soumettre(form, '/api/auth/login');
    expect(connexion.request.body).toEqual({ email, password });
    connexion.flush({ firstName: 'Camille', role: 'Admin' });
    await fixture.whenStable();
    expect(page.querySelector('h1')?.textContent).toContain('Bienvenue, Camille');

    expect(Array.from(page.querySelectorAll('nav a'), (link) => link.getAttribute('href'))).toEqual(
      ['/formules', '/horaire', '/create-client-profile'],
    );
    expect(page.querySelector('.compte')?.textContent).toContain('Camille');

    page.querySelector<HTMLButtonElement>('.deconnexion')!.click();
    http
      .expectOne({ method: 'POST', url: '/api/auth/logout' })
      .flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(router.url).toBe('/connexion');
    expect(page.querySelector('h1')?.textContent).toBe('Se connecter');
  });

  it('affiche les formules Aquabike sans connexion', async () => {
    const fixture = TestBed.createComponent(App);
    await router.navigateByUrl('/formules');
    fixture.detectChanges();

    http.expectNone('/api/auth/session');
    http.expectOne({ method: 'GET', url: '/api/subscription-plans' }).flush([
      {
        id: 1,
        name: '1 séance',
        sessionCount: 1,
        validityDuration: 0,
        durationUnit: 'Week',
        price: 17,
      },
      {
        id: 2,
        name: '10 séances - 5 semaines',
        sessionCount: 10,
        validityDuration: 5,
        durationUnit: 'Week',
        price: 110,
      },
    ]);

    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('h1')?.textContent).toContain('Nos formules');
    expect(page.querySelectorAll('.plan-card')).toHaveLength(2);
    expect(page.textContent).toContain('Séance unique');
    expect(page.textContent).toContain('5 semaines');
  });

  it('réserve depuis l’horaire, met à jour les places et affiche le refus du backend', async () => {
    const fixture = TestBed.createComponent(App);
    await router.navigateByUrl('/horaire');
    fixture.detectChanges();

    const startsAt = new Date();
    startsAt.setHours(23, 59, 0, 0);
    const session = {
      activityType: 'Aquabike',
      startsAt: startsAt.toISOString(),
      maxParticipants: 16,
      remainingPlaces: 16,
      status: 'Scheduled',
      cancellationReason: null,
    };
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    http.expectOne('/api/sessions').flush([{ id: 1, ...session }, { id: 2, ...session }]);

    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelectorAll('.carte button')).toHaveLength(2);
    page.querySelector<HTMLButtonElement>('.carte button')!.click();
    http.expectOne({ method: 'POST', url: '/api/sessions/1/reservations' }).flush({
      sessionId: 1, remainingPlaces: 15, remainingCredits: 0,
    });
    await fixture.whenStable();
    expect(page.querySelector('.carte')?.textContent).toContain('15 / 16 places');
    expect(page.querySelector('.carte')?.textContent).toContain('Réservée');
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Réservation confirmée.');

    page.querySelector<HTMLButtonElement>('.carte button')!.click();
    http.expectOne({ method: 'POST', url: '/api/sessions/2/reservations' }).flush(
      { error: 'Il ne reste plus de séance sur ton abonnement.' },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'Il ne reste plus de séance sur ton abonnement.',
    );
  });
});
