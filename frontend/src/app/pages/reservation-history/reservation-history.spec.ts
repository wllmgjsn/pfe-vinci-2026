import { registerLocaleData } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { LOCALE_ID } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import localeFrBe from '@angular/common/locales/fr-BE';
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
    http.expectOne('/api/subscriptions/me').flush([]);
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
    http.expectOne('/api/subscriptions/me').flush([]);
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
    http.expectOne('/api/subscriptions/me').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent)
      .toContain('Impossible de charger vos réservations');
  });

  function render(): ComponentFixture<ReservationHistory> {
    const fixture = TestBed.createComponent(ReservationHistory);
    fixture.detectChanges();
    return fixture;
  }
});
