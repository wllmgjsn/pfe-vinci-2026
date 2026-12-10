import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { App } from './app';
import { routes } from './app.routes';
import { AccountApi } from './core/account-api.service';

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

  afterEach(() => {
    // The header bell loads the notifications of a signed-in user.
    http.match('/api/notifications/me').forEach((request) => request.flush({ userId: 1, items: [] }));
    http.verify();
  });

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
      'Votre compte a bien été créé.',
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

  it('réserve la création de profil client à l’équipe et ouvre le profil créé', async () => {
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
    const navigation = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    remplir(form, { firstName: 'Camille', lastName: 'Dupont', email });

    const creation = soumettre(form, '/api/clients');
    expect(creation.request.body.birthDate).toBeNull();
    creation.flush(
      { id: 1, firstName: 'Camille', lastName: 'Dupont', email },
      { status: 201, statusText: 'Created' },
    );
    await fixture.whenStable();
    expect(navigation).toHaveBeenCalledWith('/clients/1');
    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'Profil de Camille Dupont créé.',
    );

    remplir(form, { firstName: 'Camille', lastName: 'Dupont', email });
    soumettre(form, '/api/clients').flush(
      { id: 1, firstName: 'Camille', lastName: 'Dupont', email },
      { status: 200, statusText: 'OK' },
    );
    await fixture.whenStable();
    expect(navigation).toHaveBeenCalledTimes(1);
    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'Cet e-mail existe déjà',
    );
  });

  it('refuse un mauvais mot de passe puis ouvre et ferme la session client', async () => {
    const { fixture, page, form } = await ouvrir('/connexion');
    expect(Array.from(page.querySelectorAll('header nav a'), (link) => link.getAttribute('href'))).toEqual(
      ['/formules', '/horaires', '/connexion', '/inscription'],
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
    await new Promise((resolve) => setTimeout(resolve));
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Admin' });
    await fixture.whenStable();
    expect(router.url).toBe('/dashboard');
    expect(page.querySelector('h1')?.textContent).toContain('Bienvenue, Camille');

    expect(Array.from(page.querySelectorAll('header nav a'), (link) => link.getAttribute('href'))).toEqual(
      ['/dashboard'],
    );
    expect(Array.from(page.querySelectorAll('app-dashboard a'), (link) => link.getAttribute('href'))).toEqual([
      '/search-client',
      '/create-client-profile',
      '/gestion/planning',
      '/justificatifs',
      '/gestion/comptes',
      '/horaires',
      '/formules',
    ]);
    expect(page.querySelector('.compte')?.textContent).toContain('Camille');

    page.querySelector<HTMLButtonElement>('.deconnexion')!.click();
    http
      .expectOne({ method: 'POST', url: '/api/auth/logout' })
      .flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(router.url).toBe('/');
    expect(page.querySelector('.deconnexion')).toBeNull();
  });

  it('présente les activités au visiteur et renvoie un utilisateur connecté vers son tableau de bord', async () => {
    const fixture = TestBed.createComponent(App);
    const aller = async (reponse: (requete: TestRequest) => void) => {
      const navigation = router.navigateByUrl('/');
      await new Promise((resolve) => setTimeout(resolve));
      reponse(http.expectOne('/api/auth/session'));
      await navigation;
      fixture.detectChanges();
    };

    await aller((requete) => requete.flush(null, { status: 401, statusText: 'Unauthorized' }));
    const page = fixture.nativeElement as HTMLElement;
    expect(router.url).toBe('/');
    expect(Array.from(page.querySelectorAll('article h3'), (titre) => titre.textContent)).toEqual(
      ['Aquabike', 'Aquagym', 'Aquapower'],
    );

    await router.navigateByUrl('/inscription');
    const navigation = router.navigateByUrl('/');
    await new Promise((resolve) => setTimeout(resolve));
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    // The dashboard guard checks the session again.
    await new Promise((resolve) => setTimeout(resolve));
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    await navigation;
    expect(router.url).toBe('/dashboard');
  });

  it('limite le tableau de bord du client à ses propres pages', async () => {
    const fixture = TestBed.createComponent(App);
    const login = firstValueFrom(TestBed.inject(AccountApi).login({ email, password }));
    http.expectOne({ method: 'POST', url: '/api/auth/login' })
      .flush({ firstName: 'Camille', role: 'Client' });
    await login;

    const navigation = router.navigateByUrl('/dashboard');
    await new Promise((resolve) => setTimeout(resolve));
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    await navigation;
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const liens = Array.from(page.querySelectorAll<HTMLAnchorElement>('app-dashboard a'));
    expect(liens.map((anchor) => anchor.getAttribute('href'))).toEqual(
      ['/horaires', '/historique-reservations', '/formules'],
    );
    expect(liens[1].textContent).toContain('Mes séances');
  });

  it('propose les activités sur la page des formules sans charger leurs plans', async () => {
    const fixture = TestBed.createComponent(App);
    await router.navigateByUrl('/formules');
    fixture.detectChanges();

    http.expectNone('/api/auth/session');
    http.expectNone('/api/subscription-plans');

    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('h1')?.textContent).toContain('Nos formules');
    expect(Array.from(page.querySelectorAll<HTMLAnchorElement>('.activity-card'), (link) =>
      link.getAttribute('href'),
    )).toEqual([
      '/formules/aquabike',
      '/formules/aquapower',
      '/formules/aquagym',
      '/formules/mixtes',
    ]);
  });

  it('affiche uniquement les formules de l’activité sélectionnée', async () => {
    const fixture = TestBed.createComponent(App);
    const login = firstValueFrom(TestBed.inject(AccountApi).login({ email, password }));
    http.expectOne({ method: 'POST', url: '/api/auth/login' })
      .flush({ firstName: 'Camille', role: 'Client' });
    await login;

    await router.navigateByUrl('/formules/aquabike');
    fixture.detectChanges();

    http.expectNone('/api/auth/session');
    http.expectOne({ method: 'GET', url: '/api/subscription-plans' }).flush([
      {
        id: 1,
        name: 'Aquabike - 10 séances',
        activityType: 'Aquabike',
        sessionCount: 10,
        validityDuration: 5,
        durationUnit: 'Week',
        price: 110,
      },
      {
        id: 2,
        name: '5 Aquabike + 5 Aquapower - 15 semaines',
        activityType: 'Aquabike',
        secondaryActivityType: 'Aquapower',
        secondarySessionCount: 5,
        sessionCount: 10,
        validityDuration: 15,
        durationUnit: 'Week',
        price: 130,
      },
      {
        id: 3,
        name: 'Aquagym - 10 séances',
        activityType: 'Aquagym',
        sessionCount: 10,
        validityDuration: 10,
        durationUnit: 'Week',
        price: 100,
      },
      {
        id: 4,
        name: 'Aquapower - 10 séances',
        activityType: 'Aquapower',
        sessionCount: 10,
        validityDuration: 10,
        durationUnit: 'Week',
        price: 120,
      },
    ]);

    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('.eyebrow')?.textContent).toContain('Aquabike');
    expect(page.querySelector('h1')?.textContent).toContain('Les formules Aquabike');
    expect(page.querySelector<HTMLAnchorElement>('.back-link')?.getAttribute('href')).toBe('/formules');
    expect(page.querySelectorAll('.plan-card')).toHaveLength(1);
    expect(page.textContent).toContain('Aquabike - 10 séances');
    expect(page.textContent).not.toContain('5 Aquabike + 5 Aquapower');
    expect(page.textContent).not.toContain('Aquagym - 10 séances');
    expect(page.textContent).not.toContain('Aquapower - 10 séances');
    expect(page.querySelector<HTMLAnchorElement>('.choose')?.getAttribute('href')).toBe('/formules/1/achat');
  });

  it('affiche les packs mixtes dans leur rubrique dédiée avec leur répartition', async () => {
    const fixture = TestBed.createComponent(App);
    const login = firstValueFrom(TestBed.inject(AccountApi).login({ email, password }));
    http.expectOne({ method: 'POST', url: '/api/auth/login' })
      .flush({ firstName: 'Camille', role: 'Client' });
    await login;

    await router.navigateByUrl('/formules/mixtes');
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/subscription-plans' }).flush([
      {
        id: 1,
        name: 'Aquabike - 10 séances',
        activityType: 'Aquabike',
        sessionCount: 10,
        validityDuration: 15,
        durationUnit: 'Week',
        price: 140,
      },
      {
        id: 2,
        name: '5 Aquabike + 5 Aquapower - 15 semaines',
        activityType: 'Aquabike',
        secondaryActivityType: 'Aquapower',
        secondarySessionCount: 5,
        sessionCount: 10,
        validityDuration: 15,
        durationUnit: 'Week',
        price: 130,
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('.eyebrow')?.textContent).toContain('Packs mixtes');
    expect(page.querySelectorAll('.plan-card')).toHaveLength(1);
    expect(page.textContent).toContain('5 Aquabike + 5 Aquapower');
    expect(page.querySelector<HTMLAnchorElement>('.choose')?.getAttribute('href')).toBe('/formules/2/achat');
  });

  it('ouvre le paiement d’une formule Aquagym', async () => {
    const fixture = TestBed.createComponent(App);
    const navigation = router.navigateByUrl('/formules/22/achat');
    await new Promise((resolve) => setTimeout(resolve));
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    await navigation;
    fixture.detectChanges();

    http.expectOne({ method: 'GET', url: '/api/subscription-plans' }).flush([
      {
        id: 22,
        name: 'Aquagym - 10 séances',
        activityType: 'Aquagym',
        sessionCount: 10,
        validityDuration: 10,
        durationUnit: 'Week',
        price: 100,
      },
    ]);
    await fixture.whenStable();

    http.expectOne({ method: 'POST', url: '/api/subscriptions/preview' }).flush({
      subscriptionId: null,
      planId: 22,
      planName: 'Aquagym - 10 séances',
      price: 100,
      sessionCount: 10,
      isQueued: false,
      startDate: '2026-12-07',
      endDate: '2027-02-15',
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('.eyebrow')?.textContent).toContain('Aquagym');
    expect(page.querySelector('.purchase-card h2')?.textContent).toContain('Aquagym - 10 séances');
    expect(page.querySelector<HTMLButtonElement>('.purchase-card button')?.textContent)
      .toContain('Passer au paiement');
  });

  it('grise une réservation confirmée et les séances sans crédit, même en rouvrant l’horaire', async () => {
    const fixture = TestBed.createComponent(App);
    await router.navigateByUrl('/horaires');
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
      isBooked: false,
      bookingBlockReason: null,
    };
    const updatedSchedule = [
      { ...session, id: 1, remainingPlaces: 15, isBooked: true },
      { ...session, id: 2, bookingBlockReason: 'NoCredits' },
    ];
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    http.expectOne('/api/sessions').flush([{ id: 1, ...session }, { id: 2, ...session }]);

    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    const choose = (index: number) => {
      page.querySelectorAll<HTMLButtonElement>('.creneau')[index].click();
      fixture.detectChanges();
      return page.querySelector<HTMLElement>('.session-card')!;
    };
    expect(page.querySelectorAll('.creneau')).toHaveLength(2);

    choose(1).querySelector('button')!.click();
    http.expectOne({ method: 'POST', url: '/api/sessions/2/reservations' }).flush(
      { error: 'Cette séance est complète.' },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Cette séance est complète.');
    http.expectOne('/api/sessions').flush([{ id: 1, ...session }, { id: 2, ...session }]);
    await fixture.whenStable();
    await Promise.resolve();

    const availableSession = choose(0);
    expect(availableSession.querySelector<HTMLButtonElement>('button')?.disabled).toBe(false);
    availableSession.querySelector<HTMLButtonElement>('button')!.click();
    http.expectOne({ method: 'POST', url: '/api/sessions/1/reservations' }).flush({
      sessionId: 1, remainingPlaces: 15, remainingCredits: 0, planName: '10 séances',
    });
    await Promise.resolve();
    http.expectOne('/api/sessions').flush(updatedSchedule);
    await fixture.whenStable();

    expect(page.querySelector('[role="status"]')?.textContent).toContain('Réservation confirmée');

    const expectInactiveSessions = () => {
      const unavailable = choose(1);
      expect(unavailable.classList).toContain('reservation-inactive');
      expect(unavailable.querySelector<HTMLButtonElement>('button')?.disabled).toBe(true);
      expect(unavailable.textContent).toContain('Plus de séance sur votre abonnement');
      const booked = choose(0);
      expect(booked.classList).toContain('reservation-inactive');
      expect(booked.textContent).toContain('15 / 16 places');
      expect(booked.textContent).toContain('Déjà réservée');
      expect(booked.querySelector('button')).toBeNull();
    };
    expectInactiveSessions();

    await router.navigateByUrl('/inscription');
    await router.navigateByUrl('/horaires');
    fixture.detectChanges();
    http.expectOne('/api/sessions').flush(updatedSchedule);
    await Promise.resolve();
    await fixture.whenStable();
    expectInactiveSessions();
  });

  it('affiche la séance unique à côté de l’abonnement et propose un seul paiement en ligne', async () => {
    const fixture = TestBed.createComponent(App);
    await router.navigateByUrl('/horaires');
    fixture.detectChanges();

    const startsAt = new Date();
    startsAt.setHours(23, 59, 0, 0);
    const session = {
      id: 21,
      activityType: 'Aquabike',
      startsAt: startsAt.toISOString(),
      maxParticipants: 16,
      remainingPlaces: 16,
      status: 'Scheduled',
      cancellationReason: null,
      isBooked: false,
      bookingBlockReason: 'NoActiveSubscription',
      singleSessionPrice: 17,
    };
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    http.expectOne('/api/sessions').flush([session]);

    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    const actions = page.querySelector('.client-booking-actions')!;
    const regular = actions.querySelector<HTMLButtonElement>('button')!;
    const single = actions.querySelector<HTMLAnchorElement>('a')!;
    expect(regular.disabled).toBe(true);
    expect(single.textContent?.toLowerCase()).toContain('séance unique');
    expect(single.textContent).toContain('17');

    single.click();
    await new Promise((resolve) => setTimeout(resolve, 0));
    http.expectOne('/api/auth/session').flush({ firstName: 'Camille', role: 'Client' });
    await fixture.whenStable();
    expect(router.url).toBe('/horaires/21/seance-unique');
    http.expectOne({ method: 'GET', url: '/api/sessions/21/reservations/single' }).flush({
      activityType: session.activityType, startsAt: session.startsAt, price: 17,
    });
    await Promise.resolve();
    await fixture.whenStable();
    const paymentButtons = page.querySelectorAll<HTMLButtonElement>('.purchase-card button');
    expect(paymentButtons).toHaveLength(1);
    expect(paymentButtons[0].textContent).toContain('Payer en ligne');

    paymentButtons[0].click();
    http.expectOne({ method: 'POST', url: '/api/sessions/21/reservations/single/simulate-payment' })
      .flush({ error: 'Cette séance est complète.' }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('Cette séance est complète.');

    paymentButtons[0].click();
    http.expectOne({ method: 'POST', url: '/api/sessions/21/reservations/single/simulate-payment' }).flush({
      sessionId: 21, remainingPlaces: 15, remainingCredits: 0,
    });
    await fixture.whenStable();
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Séance unique réservée.');
    expect(page.querySelector('.purchase-card button')).toBeNull();
  });
});
