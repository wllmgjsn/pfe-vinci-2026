import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import { Schedule } from './schedule';

describe('Horaire - participants', () => {
  let fixture: ComponentFixture<Schedule>;
  let http: HttpTestingController;
  let showModalDescriptor: PropertyDescriptor | undefined;
  let closeDescriptor: PropertyDescriptor | undefined;

  beforeEach(() => {
    showModalDescriptor = Object.getOwnPropertyDescriptor(HTMLDialogElement.prototype, 'showModal');
    closeDescriptor = Object.getOwnPropertyDescriptor(HTMLDialogElement.prototype, 'close');
    Object.defineProperty(HTMLDialogElement.prototype, 'showModal', {
      configurable: true,
      value(this: HTMLDialogElement) {
        this.setAttribute('open', '');
      },
    });
    Object.defineProperty(HTMLDialogElement.prototype, 'close', {
      configurable: true,
      value(this: HTMLDialogElement) {
        this.removeAttribute('open');
        this.dispatchEvent(new Event('close'));
      },
    });

    TestBed.configureTestingModule({
      imports: [Schedule],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'horaires', component: Schedule }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    restoreDialogMethod('showModal', showModalDescriptor);
    restoreDialogMethod('close', closeDescriptor);
  });

  it('ne montre pas le bouton aux comptes sans rôle autorisé', async () => {
    await renderSchedule();

    expect(fixture.nativeElement.textContent).not.toContain('Voir les participants');
  });

  it('n’affiche pas de places restantes négatives si une séance est sur-réservée', async () => {
    await renderSchedule(-1, 5);

    expect(fixture.nativeElement.textContent).toContain('Complète');
    expect(fixture.nativeElement.textContent).not.toContain('-1 / 5');
  });

  it('charge et affiche les vrais participants, puis ferme la fenêtre', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'student@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Sam',
      role: 'Student',
    });
    await login;

    await renderSchedule();
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();

    const participantsRequest = http.expectOne({
      method: 'GET',
      url: '/api/sessions/17/participants',
    });
    participantsRequest.flush([
      {
        clientId: 5,
        firstName: 'Camille',
        lastName: 'Dupont',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
      {
        clientId: 6,
        firstName: 'Alex',
        lastName: 'Martin',
        status: 'Present',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'PendingPayment',
      },
      {
        clientId: 7,
        firstName: 'Noor',
        lastName: 'Diallo',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Inactive',
      },
      {
        clientId: 8,
        firstName: 'Lou',
        lastName: 'Bernard',
        status: 'Absent',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Expired',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    const summary = dialog.querySelector('.capacity-summary')!;
    expect(dialog.textContent).toContain('Aquabike');
    expect(summary.children[0].textContent).toContain('4');
    expect(summary.children[0].textContent).toContain('inscrits');
    expect(summary.children[1].textContent).toContain('5');
    expect(summary.children[1].textContent).toContain('places maximum');
    expect(summary.children[2].textContent).toContain('1');
    expect(summary.children[2].textContent).toContain('place');
    expect(dialog.textContent).toContain('Dupont');
    expect(dialog.textContent).toContain('Camille');
    expect(dialog.textContent).toContain('10 séances');
    expect(dialog.textContent).toContain('Statut de l’abonnement');
    expect(dialog.textContent).toContain('Actif');
    expect(dialog.textContent).toContain('En attente de paiement');
    expect(dialog.textContent).toContain('Non actif');
    expect(dialog.textContent).toContain('Expiré');

    dialog.querySelector<HTMLButtonElement>('.close-button')!.click();
    fixture.detectChanges();
    expect(page.querySelector('dialog')).toBeNull();
  });

  it('met à jour le statut de présence dans la fenêtre après succès du PUT', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'student@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Sam',
      role: 'Student',
    });
    await login;

    await renderSchedule();
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();

    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([
      {
        clientId: 5,
        firstName: 'Camille',
        lastName: 'Dupont',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    const presentButton = dialog.querySelector<HTMLButtonElement>(
      '[aria-label="Marquer Camille Dupont présent"]',
    )!;
    presentButton.click();

    const presentRequest = http.expectOne({
      method: 'PUT',
      url: '/api/sessions/17/participants/5/attendance',
    });
    expect(presentRequest.request.body).toEqual({ status: 'Present' });
    presentRequest.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.querySelector('.attendance-status')?.textContent).toContain('Présent');
    expect(
      dialog.querySelector<HTMLButtonElement>('[aria-label="Marquer Camille Dupont présent"]')
        ?.disabled,
    ).toBe(true);

    dialog
      .querySelector<HTMLButtonElement>('[aria-label="Marquer Camille Dupont absent"]')!
      .click();
    const absentRequest = http.expectOne({
      method: 'PUT',
      url: '/api/sessions/17/participants/5/attendance',
    });
    expect(absentRequest.request.body).toEqual({ status: 'Absent' });
    absentRequest.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.querySelector('.attendance-status')?.textContent).toContain('Absent');
  });

  it('désactive la prise de présence avant le jour de la séance', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'student@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Sam',
      role: 'Student',
    });
    await login;

    const tomorrow = new Date();
    tomorrow.setDate(tomorrow.getDate() + 1);
    tomorrow.setHours(12, 0, 0, 0);
    await renderSchedule(5, 5, tomorrow.toISOString());
    const page = fixture.nativeElement as HTMLElement;

    page.querySelector<HTMLButtonElement>('.participant-button')?.click();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([
      {
        clientId: 5,
        firstName: 'Camille',
        lastName: 'Dupont',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    expect(dialog.textContent).toContain('Les présences seront disponibles le jour de la séance.');
    expect(
      dialog.querySelector<HTMLButtonElement>(
        '[aria-label="Marquer Camille Dupont présent"]',
      )?.disabled,
    ).toBe(true);
    dialog
      .querySelector<HTMLButtonElement>('[aria-label="Marquer Camille Dupont présent"]')!
      .click();
    http.expectNone({
      method: 'PUT',
      url: '/api/sessions/17/participants/5/attendance',
    });
  });

  it('permet à un administrateur de confirmer un ajout malgré une séance complète', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'admin@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Ada',
      role: 'Admin',
    });
    await login;

    await renderSchedule(0, 1, new Date(Date.now() + 60 * 60 * 1000).toISOString());
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    expect(dialog.textContent).toContain('Ajouter un client');
    dialog.querySelector<HTMLButtonElement>('.add-client-button')!.click();
    fixture.detectChanges();

    const search = dialog.querySelector<HTMLInputElement>('#client-search')!;
    search.value = 'Camille';
    search.dispatchEvent(new Event('input'));
    expect(dialog.textContent).not.toContain('Aucun client trouvé.');
    await waitForClientSearch();
    http
      .expectOne('/api/clients?query=Camille')
      .flush([{ id: 5, firstName: 'Camille', lastName: 'Dupont' }]);
    await fixture.whenStable();
    fixture.detectChanges();

    dialog.querySelector<HTMLButtonElement>('.client-search-result')!.click();
    fixture.detectChanges();
    expect(dialog.querySelector('.client-search-result')?.getAttribute('aria-pressed')).toBe(
      'true',
    );
    dialog.querySelector<HTMLButtonElement>('.client-add-actions .accent')!.click();
    const initialRequest = http.expectOne({
      method: 'POST',
      url: '/api/sessions/17/participants',
    });
    expect(initialRequest.request.body).toEqual({ clientId: 5, confirmOverride: false });
    initialRequest.flush(
      {
        code: 'confirmation_required',
        warnings: ['La séance est complète. R12 permet de confirmer malgré cette capacité.'],
      },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    fixture.detectChanges();
    expect(dialog.textContent).toContain('Confirmation requise');
    expect(dialog.querySelector('.feedback-warning')).not.toBeNull();

    dialog.querySelector<HTMLButtonElement>('.client-add-actions .accent')!.click();
    const confirmationRequest = http.expectOne({
      method: 'POST',
      url: '/api/sessions/17/participants',
    });
    expect(confirmationRequest.request.body).toEqual({ clientId: 5, confirmOverride: true });
    confirmationRequest.flush({
      clientId: 5,
      firstName: 'Camille',
      lastName: 'Dupont',
      status: 'Confirmed',
      subscriptionPlanName: '10 séances',
      subscriptionStatus: 'Active',
    });
    await fixture.whenStable();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([
      {
        clientId: 5,
        firstName: 'Camille',
        lastName: 'Dupont',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
    ]);
    http.expectOne({ method: 'GET', url: '/api/sessions' }).flush([
      {
        id: 17,
        activityType: 'Aquabike',
        startsAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
        maxParticipants: 1,
        remainingPlaces: 0,
        status: 'Scheduled',
        cancellationReason: null,
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.textContent).toContain('Camille');
    expect(dialog.textContent).toContain('a été ajouté à la séance');
  });

  it('annule depuis la carte dans une modale indépendante avec le nombre de participants', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'admin@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Ada',
      role: 'Admin',
    });
    await login;

    const startsAt = new Date(Date.now() + 60 * 60 * 1000).toISOString();
    await renderSchedule(5, 5, startsAt);
    const page = fixture.nativeElement as HTMLElement;
    const cancelButton = page.querySelector<HTMLButtonElement>(
      '.session-card-actions .cancel-session-button',
    )!;
    const participantsButton = page.querySelector('.participant-button');
    expect(participantsButton).not.toBeNull();
    expect(cancelButton.parentElement).toBe(participantsButton?.parentElement);
    cancelButton.click();
    fixture.detectChanges();

    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([
      {
        clientId: 5,
        firstName: 'Camille',
        lastName: 'Dupont',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
      {
        clientId: 6,
        firstName: 'Alex',
        lastName: 'Martin',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector<HTMLDialogElement>('dialog.cancellation-dialog[open]')!;
    expect(page.querySelector('dialog[aria-labelledby="participants-title"]')).toBeNull();
    expect(dialog.textContent).toContain('Aquabike');
    expect(dialog.querySelector('.dialog-session-meta')?.textContent).toContain('2026');
    expect(dialog.querySelector('.dialog-session-meta')?.textContent).toContain('à');
    expect(dialog.textContent).toContain('2 participants');
    expect(dialog.textContent).toContain('Confirmer l’annulation de la séance');
    expect(dialog.textContent).toContain('séances recréditées (séances uniques remboursées)');
    const listedBefore = Array.from(dialog.querySelectorAll('.cancellation-participant-list li')).map((li) =>
      li.textContent?.replace(/\s+/g, ' ').trim(),
    );
    expect(listedBefore).toEqual(['Camille Dupont 10 séances', 'Alex Martin 10 séances']);

    const confirmButton = dialog.querySelector<HTMLButtonElement>(
      '.cancel-session-confirm-button',
    )!;
    expect(confirmButton.disabled).toBe(true);
    const reason = dialog.querySelector<HTMLTextAreaElement>('#cancellation-reason')!;
    reason.value = 'Coach malade';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(confirmButton.disabled).toBe(false);
    confirmButton.click();

    const cancellationRequest = http.expectOne({
      method: 'POST',
      url: '/api/sessions/17/cancel',
    });
    expect(cancellationRequest.request.body).toEqual({ reason: 'Coach malade' });
    cancellationRequest.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    http.expectNone({ method: 'GET', url: '/api/sessions/17/participants' });
    http.expectOne({ method: 'GET', url: '/api/sessions' }).flush([
      {
        id: 17,
        activityType: 'Aquabike',
        startsAt,
        maxParticipants: 5,
        remainingPlaces: 5,
        status: 'Cancelled',
        cancellationReason: 'Coach malade',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.textContent).toContain('La séance a été annulée. 2 participants prévenus.');
    expect(dialog.textContent).toContain('2 participants');
    expect(dialog.querySelectorAll('.cancellation-participant-list li').length).toBe(2);
    expect(page.textContent).toContain('Annulée');
    expect(page.textContent).toContain('Coach malade');
    dialog.querySelector<HTMLButtonElement>('.close-button')!.click();
    fixture.detectChanges();
    expect(page.querySelector('dialog.cancellation-dialog')).toBeNull();
  });

  it('bloque Échap et le fond pendant l’annulation, puis remplace le formulaire si la séance est déjà annulée', async () => {
    await loginAsAdmin();
    const startsAt = new Date(Date.now() + 60 * 60 * 1000).toISOString();
    await renderSchedule(5, 5, startsAt);
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.cancel-session-button')!.click();
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector<HTMLDialogElement>('dialog.cancellation-dialog[open]')!;
    expect(dialog.textContent).toContain('0 participant');
    expect(dialog.textContent).not.toContain('0 participants');
    expect(dialog.textContent).toContain('Aucun participant n’est inscrit à cette séance.');
    expect(dialog.querySelector('.cancellation-participant-list')).toBeNull();

    const reason = dialog.querySelector<HTMLTextAreaElement>('#cancellation-reason')!;
    reason.value = 'Coach malade';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    dialog.querySelector<HTMLButtonElement>('.cancel-session-confirm-button')!.click();
    fixture.detectChanges();

    const escape = new Event('cancel', { cancelable: true });
    dialog.dispatchEvent(escape);
    dialog.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    fixture.detectChanges();
    expect(escape.defaultPrevented).toBe(true);
    expect(dialog.hasAttribute('open')).toBe(true);

    http.expectOne({ method: 'POST', url: '/api/sessions/17/cancel' }).flush(
      { code: 'session_already_cancelled' },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    http.expectOne({ method: 'GET', url: '/api/sessions' }).flush([
      { id: 17, activityType: 'Aquabike', startsAt, maxParticipants: 5, remainingPlaces: 5, status: 'Cancelled', cancellationReason: 'Autre motif' },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.textContent).toContain('Cette séance est déjà annulée.');
    expect(dialog.querySelector('#cancellation-reason')).toBeNull();
    expect(Array.from(dialog.querySelectorAll('button')).map((b) => b.textContent?.trim())).toContain('Fermer');
    expect(page.textContent).toContain('Autre motif');
  });

  it('ignore une réponse d’annulation arrivée après la fermeture de la fenêtre', async () => {
    await loginAsAdmin();
    const startsAt = new Date(Date.now() + 60 * 60 * 1000).toISOString();
    await renderSchedule(5, 5, startsAt);
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.cancel-session-button')!.click();
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector<HTMLDialogElement>('dialog.cancellation-dialog[open]')!;
    const reason = dialog.querySelector<HTMLTextAreaElement>('#cancellation-reason')!;
    reason.value = 'Coach malade';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    dialog.querySelector<HTMLButtonElement>('.cancel-session-confirm-button')!.click();
    dialog.close();
    fixture.detectChanges();

    http.expectOne({ method: 'POST', url: '/api/sessions/17/cancel' }).flush(null, {
      status: 204,
      statusText: 'No Content',
    });
    await fixture.whenStable();
    fixture.detectChanges();

    http.expectNone({ method: 'GET', url: '/api/sessions' });
    expect(page.querySelector('dialog.cancellation-dialog')).toBeNull();
  });

  it('ne propose pas « Voir les participants » sur une séance annulée, mais garde le badge et le motif', async () => {
    await loginAsAdmin();
    fixture = TestBed.createComponent(Schedule);
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/sessions' }).flush([
      {
        id: 17,
        activityType: 'Aquabike',
        startsAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
        maxParticipants: 5,
        remainingPlaces: 5,
        status: 'Cancelled',
        cancellationReason: 'Panne de chauffage',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const card = page.querySelector('.session-card')!;
    expect(card.querySelector('.participant-button')).toBeNull();
    expect(card.querySelector('.cancel-session-button')).toBeNull();
    expect(card.querySelector('.session-card-actions')).toBeNull();
    expect(card.textContent).toContain('Annulée');
    expect(card.textContent).toContain('Panne de chauffage');
  });

  async function loginAsAdmin(): Promise<void> {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'admin@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({ firstName: 'Ada', role: 'Admin' });
    await login;
  }

  it('permet à un administrateur de retirer un participant et actualise la séance', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'admin@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Ada',
      role: 'Admin',
    });
    await login;

    const startsAt = new Date(Date.now() + 60 * 60 * 1000).toISOString();
    await renderSchedule(3, 5, startsAt);
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([
      {
        clientId: 5,
        firstName: 'Camille',
        lastName: 'Dupont',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
      {
        clientId: 6,
        firstName: 'Alex',
        lastName: 'Martin',
        status: 'Present',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    const removeButtons = dialog.querySelectorAll<HTMLButtonElement>('.remove-participant-button');
    expect(removeButtons.length).toBe(2);
    expect(removeButtons[0].disabled).toBe(false);
    expect(removeButtons[1].disabled).toBe(true);

    removeButtons[0].click();
    fixture.detectChanges();
    expect(dialog.textContent).toContain('Retirer Camille Dupont ?');
    expect(dialog.querySelector('.removal-panel input')).toBeNull();
    const confirmButton = dialog.querySelector<HTMLButtonElement>(
      '.remove-participant-confirm-button',
    )!;
    expect(confirmButton).not.toBeNull();
    confirmButton.click();

    http.expectOne({
      method: 'DELETE',
      url: '/api/sessions/17/participants/5',
    }).flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([
      {
        clientId: 6,
        firstName: 'Alex',
        lastName: 'Martin',
        status: 'Present',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
    ]);
    http.expectOne({ method: 'GET', url: '/api/sessions' }).flush([
      {
        id: 17,
        activityType: 'Aquabike',
        startsAt,
        maxParticipants: 5,
        remainingPlaces: 4,
        status: 'Scheduled',
        cancellationReason: null,
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.textContent).toContain('Camille Dupont a été retiré');
    const participantTable = dialog.querySelector('.participant-table');
    expect(participantTable?.textContent).toContain('Alex');
    expect(participantTable?.textContent).not.toContain('Camille');
    expect(dialog.querySelector('.capacity-summary')?.children[2].textContent).toContain('4');
  });

  it('explique qu’une confirmation ne crée pas un abonnement manquant', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'admin@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Ada',
      role: 'Admin',
    });
    await login;

    await renderSchedule(5, 5, new Date(Date.now() + 60 * 60 * 1000).toISOString());
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    dialog.querySelector<HTMLButtonElement>('.add-client-button')!.click();
    fixture.detectChanges();
    const search = dialog.querySelector<HTMLInputElement>('#client-search')!;
    search.value = 'Camille';
    search.dispatchEvent(new Event('input'));
    await waitForClientSearch();
    http
      .expectOne('/api/clients?query=Camille')
      .flush([{ id: 5, firstName: 'Camille', lastName: 'Dupont' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    dialog.querySelector<HTMLButtonElement>('.client-search-result')!.click();
    fixture.detectChanges();
    dialog.querySelector<HTMLButtonElement>('.client-add-actions .accent')!.click();
    http.expectOne({ method: 'POST', url: '/api/sessions/17/participants' }).flush(
      {
        code: 'confirmation_required',
        warnings: ['Aucun abonnement valide disponible.'],
      },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    fixture.detectChanges();

    dialog.querySelector<HTMLButtonElement>('.client-add-actions .accent')!.click();
    http
      .expectOne({ method: 'POST', url: '/api/sessions/17/participants' })
      .flush(
        { code: 'subscription_required' },
        { status: 422, statusText: 'Unprocessable Entity' },
      );
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.textContent).toContain('aucun abonnement valide ne peut être associé');
    expect(dialog.querySelector('.feedback-error')).not.toBeNull();
    expect(dialog.querySelector<HTMLButtonElement>('.client-add-actions .accent')!.disabled).toBe(
      true,
    );
  });

  it('annule une recherche obsolète et n’affiche les résultats que de la dernière saisie', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'admin@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Ada',
      role: 'Admin',
    });
    await login;

    await renderSchedule();
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    dialog.querySelector<HTMLButtonElement>('.add-client-button')!.click();
    fixture.detectChanges();
    const search = dialog.querySelector<HTMLInputElement>('#client-search')!;
    search.value = 'Brigitte';
    search.dispatchEvent(new Event('input'));
    await waitForClientSearch();
    const obsoleteRequest = http.expectOne('/api/clients?query=Brigitte');

    search.value = 'Olivier';
    search.dispatchEvent(new Event('input'));
    expect(obsoleteRequest.cancelled).toBe(true);
    http.expectNone('/api/clients?query=Olivier');
    await waitForClientSearch();
    http
      .expectOne('/api/clients?query=Olivier')
      .flush([{ id: 10, firstName: 'Olivier', lastName: 'Tennis' }]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.textContent).toContain('Olivier Tennis');
    expect(dialog.textContent).not.toContain('Brigitte');
  });

  it('affiche l’état vide uniquement après une recherche terminée sans résultat', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'admin@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Ada',
      role: 'Admin',
    });
    await login;

    await renderSchedule();
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = page.querySelector('dialog[open]')!;
    dialog.querySelector<HTMLButtonElement>('.add-client-button')!.click();
    fixture.detectChanges();
    const search = dialog.querySelector<HTMLInputElement>('#client-search')!;
    search.value = 'Z';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(dialog.textContent).not.toContain('Aucun client trouvé.');

    await waitForClientSearch();
    http.expectOne('/api/clients?query=Z').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(dialog.textContent).toContain('Aucun client trouvé.');
  });

  it('permet à un étudiant d’ajouter un client, sans pouvoir en retirer', async () => {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: 'student@example.com', password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      firstName: 'Sam',
      role: 'Student',
    });
    await login;

    await renderSchedule(5, 5, new Date(Date.now() + 60 * 60 * 1000).toISOString());
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('.participant-button')?.click();
    http.expectOne({ method: 'GET', url: '/api/sessions/17/participants' }).flush([
      {
        clientId: 5,
        firstName: 'Camille',
        lastName: 'Dupont',
        status: 'Confirmed',
        subscriptionPlanName: '10 séances',
        subscriptionStatus: 'Active',
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.querySelector('.add-client-button')).not.toBeNull();
    expect(page.querySelector('.cancel-session-button')).toBeNull();
    expect(page.querySelector('.remove-participant-button')).toBeNull();
  });

  it('affiche dans le calendrier le détail de l’horaire choisi', async () => {
    const day = new Date();
    day.setDate(day.getDate() + 1);
    const at = (hour: number) => new Date(new Date(day).setHours(hour, 0, 0, 0)).toISOString();

    fixture = TestBed.createComponent(Schedule);
    fixture.detectChanges();
    http.expectOne('/api/auth/session').flush(null, { status: 401, statusText: 'Unauthorized' });
    http.expectOne('/api/sessions').flush(
      [10, 11].map((hour) => ({
        id: hour,
        activityType: 'Aquabike',
        startsAt: at(hour),
        maxParticipants: 5,
        remainingPlaces: hour === 10 ? 5 : 0,
        status: 'Scheduled',
        cancellationReason: null,
      })),
    );
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const slots = page.querySelectorAll<HTMLButtonElement>('.creneau');
    expect(page.querySelector('.jour.choisi')?.textContent?.trim()).toBe(String(day.getDate()));
    expect(slots.length).toBe(2);
    expect(page.querySelector('.session-card')?.textContent).toContain('5 / 5');

    slots[1].click();
    fixture.detectChanges();

    expect(page.querySelectorAll('.session-card').length).toBe(1);
    expect(page.querySelector('.session-card')?.textContent).toContain('Complète');
  });

  it('montre un jour aux séances annulées comme indisponible, et non comme complet', async () => {
    const now = new Date();
    const dateOf = (offset: number) => new Date(now.getFullYear(), now.getMonth() + 1, 1 + offset, 10);
    const dayAt = (offset: number) => dateOf(offset).toISOString();

    fixture = TestBed.createComponent(Schedule);
    fixture.detectChanges();
    http.expectOne('/api/auth/session').flush(null, { status: 401, statusText: 'Unauthorized' });
    http.expectOne('/api/sessions').flush([
      { id: 1, activityType: 'Aquabike', startsAt: dayAt(1), maxParticipants: 5, remainingPlaces: 5, status: 'Cancelled', cancellationReason: 'Vidange' },
      { id: 2, activityType: 'Aquabike', startsAt: dayAt(2), maxParticipants: 5, remainingPlaces: 0, status: 'Scheduled', cancellationReason: null },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const day = (offset: number) =>
      Array.from(page.querySelectorAll<HTMLElement>('.jour')).find(
        (d) => d.textContent?.trim() === String(dateOf(offset).getDate()),
      );

    expect(day(1)?.classList).toContain('indisponible');
    expect(day(1)?.classList).not.toContain('complet');
    expect(day(1)?.getAttribute('aria-label')).toContain('indisponible');
    expect(day(2)?.classList).toContain('complet');
    expect(page.querySelector('.legende')?.textContent).toContain('Indisponible');
  });

  it('ouvre l’activité, le jour et la séance demandés par ?seance (retour après un paiement)', async () => {
    const now = new Date();
    const startsAt = new Date(now.getFullYear(), now.getMonth() + 1, 12, 18, 30).toISOString();
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/horaires?seance=7', Schedule);

    http.expectOne('/api/auth/session').flush(null, { status: 401, statusText: 'Unauthorized' });
    http.expectOne('/api/sessions').flush([
      { id: 3, activityType: 'Aquabike', startsAt, maxParticipants: 5, remainingPlaces: 5, status: 'Scheduled', cancellationReason: null },
      { id: 7, activityType: 'Aquapower', startsAt, maxParticipants: 5, remainingPlaces: 4, status: 'Scheduled', cancellationReason: null },
    ]);
    await harness.fixture.whenStable();
    harness.detectChanges();

    const page = harness.routeNativeElement as HTMLElement;
    expect(page.querySelector('h1')?.textContent).toContain('Aquapower');
    expect(page.querySelector('.jour.choisi')?.textContent?.trim()).toBe('12');
    expect(page.querySelector('.session-card')?.textContent).toContain('4 / 5');
  });

  async function renderSchedule(
    remainingPlaces = 5,
    maxParticipants = 5,
    startsAt = new Date().toISOString(),
  ): Promise<void> {
    fixture = TestBed.createComponent(Schedule);
    fixture.detectChanges();
    if (!TestBed.inject(AccountApi).current()) {
      http.expectOne({ method: 'GET', url: '/api/auth/session' })
        .flush(null, { status: 401, statusText: 'Unauthorized' });
    }
    http.expectOne({ method: 'GET', url: '/api/sessions' }).flush([
      {
        id: 17,
        activityType: 'Aquabike',
        startsAt,
        maxParticipants,
        remainingPlaces,
        status: 'Scheduled',
        cancellationReason: null,
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function restoreDialogMethod(name: 'showModal' | 'close', descriptor?: PropertyDescriptor): void {
    if (descriptor) {
      Object.defineProperty(HTMLDialogElement.prototype, name, descriptor);
    } else {
      Reflect.deleteProperty(HTMLDialogElement.prototype, name);
    }
  }

  async function waitForClientSearch(): Promise<void> {
    await new Promise((resolve) => setTimeout(resolve, 350));
  }
});
