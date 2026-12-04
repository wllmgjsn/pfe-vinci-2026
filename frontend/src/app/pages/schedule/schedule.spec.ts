import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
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
      providers: [provideHttpClient(), provideHttpClientTesting()],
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
        subscriptionStatus: 'Upcoming',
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
    expect(dialog.textContent).toContain('À venir');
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

  async function renderSchedule(remainingPlaces = 5, maxParticipants = 5): Promise<void> {
    fixture = TestBed.createComponent(Schedule);
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/sessions' }).flush([
      {
        id: 17,
        activityType: 'Aquabike',
        startsAt: new Date().toISOString(),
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
});
