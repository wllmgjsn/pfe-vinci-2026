import { registerLocaleData } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { LOCALE_ID } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import localeFrBe from '@angular/common/locales/fr-BE';
import { Ui } from '../../core/ui.service';
import { ReservationHistory } from './reservation-history';

registerLocaleData(localeFrBe);

describe('Historique des réservations', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [ReservationHistory],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: LOCALE_ID, useValue: 'fr-BE' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('affiche les statuts en français et la présence non renseignée', async () => {
    const fixture = render();
    const page = fixture.nativeElement as HTMLElement;

    expect(page.querySelector('[role="status"]')?.textContent).toContain('Chargement');
    http.expectOne('/api/reservations/me/upcoming').flush([
      { sessionId: 5, startsAt: '2026-12-10T18:30:00Z', activityType: 'Aquabike', status: 'Confirmed' },
    ]);
    http.expectOne('/api/reservations/me/history').flush([
      { sessionId: 1, startsAt: '2026-12-01T18:30:00Z', activityType: 'Aquabike', status: 'Confirmed' },
      { sessionId: 2, startsAt: '2026-11-28T18:30:00Z', activityType: 'Aquagym', status: 'Present' },
      { sessionId: 3, startsAt: '2026-11-24T18:30:00Z', activityType: 'Aquapower', status: 'Absent' },
      { sessionId: 4, startsAt: '2026-11-20T18:30:00Z', activityType: 'Aquabike', status: 'Cancelled' },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.textContent).toContain('19:30');
    expect(page.textContent).toContain('Prochaines séances');
    expect(page.textContent).toContain('10 décembre 2026');
    expect(Array.from(page.querySelectorAll('.badge'), (badge) => badge.textContent?.trim()))
      .toEqual(['Réservée', 'Présence non renseignée', 'Présente', 'Absente', 'Annulée']);
  });

  it('affiche un état vide', async () => {
    const fixture = render();
    http.expectOne('/api/reservations/me/upcoming').flush([]);
    http.expectOne('/api/reservations/me/history').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Aucune réservation à venir.');
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Aucune séance passée ou annulée.');
  });

  it('signale explicitement une erreur de chargement', async () => {
    const fixture = render();
    http.expectOne('/api/reservations/me/upcoming').flush([]);
    http.expectOne('/api/reservations/me/history').flush(
      { error: 'failure' },
      { status: 500, statusText: 'Server Error' },
    );
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent)
      .toContain('Impossible de charger vos réservations');
  });

  it('annule une réservation et l’ajoute à l’historique', async () => {
    const fixture = render();
    const page = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/reservations/me/upcoming').flush([
      { sessionId: 5, startsAt: '2026-12-10T18:30:00Z', activityType: 'Aquabike', status: 'Confirmed' },
    ]);
    http.expectOne('/api/reservations/me/history').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    page.querySelector<HTMLButtonElement>('.cancel-reservation')!.click();
    const request = http.expectOne('/api/reservations/me/5/cancel');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ confirmAfterDeadline: false });
    request.flush({ creditRestored: true });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.querySelector('.cancel-reservation')).toBeNull();
    expect(page.textContent).toContain('Aucune réservation à venir.');
    expect(page.textContent).toContain('Annulée');
    expect(TestBed.inject(Ui).message()?.texte).toContain('Une séance a été rendue');
  });

  it('demande confirmation après le délai avant de soumettre l’annulation', async () => {
    const fixture = render();
    const page = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/reservations/me/upcoming').flush([
      { sessionId: 5, startsAt: '2026-12-10T18:30:00Z', activityType: 'Aquabike', status: 'Confirmed' },
    ]);
    http.expectOne('/api/reservations/me/history').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    page.querySelector<HTMLButtonElement>('.cancel-reservation')!.click();
    http.expectOne('/api/reservations/me/5/cancel').flush(
      { code: 'confirmation_required', message: 'Aucun crédit ne sera rendu.' },
      { status: 409, statusText: 'Conflict' },
    );
    await Promise.resolve();
    const ui = TestBed.inject(Ui);
    expect(ui.confirmation()?.question).toBe('Aucun crédit ne sera rendu.');
    ui.repondre(true);
    await Promise.resolve();

    const confirmationRequest = http.expectOne('/api/reservations/me/5/cancel');
    expect(confirmationRequest.request.body).toEqual({ confirmAfterDeadline: true });
    confirmationRequest.flush({ creditRestored: false });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.textContent).toContain('Annulée');
    expect(ui.message()?.texte).toContain('ne sera pas rendue');
  });

  function render(): ComponentFixture<ReservationHistory> {
    const fixture = TestBed.createComponent(ReservationHistory);
    fixture.detectChanges();
    return fixture;
  }
});
