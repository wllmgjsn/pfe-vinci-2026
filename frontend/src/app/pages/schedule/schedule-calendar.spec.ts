import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { ScheduleSession } from '../../core/schedule-api.service';
import { Schedule } from './schedule';

describe('Horaire - navigation du calendrier', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2025-12-29T12:00:00Z'));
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
    vi.restoreAllMocks();
    http.verify();
  });

  it('partage la sélection Bruxelles entre les deux vues au changement d’année', async () => {
    const { harness, page } = await open('/horaires?seance=2&activite=Aquagym', [
      session(1, '2025-12-31T10:00:00Z', 'Aquapower'),
      session(2, '2025-12-31T23:30:00Z', 'Aquapower'),
      session(3, '2026-01-03T10:00:00Z', 'Aquapower'),
    ]);

    expect(page.querySelector('h1')?.textContent).toContain('Aquapower');
    expect(page.querySelector('.jour.choisi')?.textContent?.trim()).toBe('1');
    expect(page.querySelector('.session-card .prix')?.textContent).toBe('00:30');

    click(harness, page, 'Semaine');
    const dates = Array.from(page.querySelectorAll('.week-date strong'), (cell) => cell.textContent?.trim());
    expect(dates).toEqual(['29', '30', '31', '1', '2', '3', '4']);
    expect(page.querySelector('.mois strong')?.textContent).toMatch(/2025.*2026/s);
    expect(page.querySelector('.session-card .prix')?.textContent).toBe('00:30');

    click(harness, page, 'Mois');
    expect(page.querySelector('.jour.choisi')?.textContent?.trim()).toBe('1');
    expect(page.querySelector('.session-card .prix')?.textContent).toBe('00:30');
    http.expectNone('/api/sessions');
  });

  it('navigue par mois et par semaine dans les bornes des séances reçues', async () => {
    const { harness, page } = await open('/horaires?activite=Aquagym', [
      session(1, '2025-12-30T10:00:00Z', 'Aquagym'),
      session(2, '2026-01-07T10:00:00Z', 'Aquagym'),
      session(3, '2026-04-04T10:00:00Z', 'Aquabike'),
    ]);

    expect(page.querySelector('h1')?.textContent).toContain('Aquagym');
    expect(button(page, 'Mois précédent').disabled).toBe(true);
    click(harness, page, 'Mois suivant');
    expect(page.querySelector('.jour.choisi')?.textContent?.trim()).toBe('7');
    expect(button(page, 'Mois suivant').disabled).toBe(true);

    click(harness, page, 'Semaine');
    expect(button(page, 'Semaine suivante').disabled).toBe(true);
    click(harness, page, 'Semaine précédente');
    expect(page.querySelector('.week-date.choisi strong')?.textContent).toBe('30');
    expect(button(page, 'Semaine précédente').disabled).toBe(true);

    click(harness, page, 'Aujourd’hui');
    expect(page.querySelector('.week-date.choisi')?.getAttribute('aria-current')).toBe('date');
    expect(page.querySelector('.journee')?.textContent).toContain('Aucune séance ce jour');
    http.expectNone('/api/sessions');
  });

  it('affiche les états des créneaux à partir des données reçues', async () => {
    const { harness, page } = await open('/horaires', [
      session(1, '2025-12-29T09:00:00Z'),
      { ...session(2, '2025-12-29T13:00:00Z'), remainingPlaces: 0 },
      { ...session(3, '2025-12-29T14:00:00Z'), status: 'Cancelled' },
      { ...session(4, '2025-12-29T15:00:00Z'), isBooked: true },
      session(5, '2025-12-29T16:00:00Z'),
    ], 'Client');

    const slots = Array.from(page.querySelectorAll<HTMLButtonElement>('.creneaux .creneau'));
    expect(slots.map((slot) => slot.querySelector('span')?.textContent?.trim())).toEqual([
      'Commencée', 'Complète', 'Annulée', 'Déjà réservée', '5 places libres',
    ]);
    slots[3].click();
    harness.detectChanges();
    expect(page.querySelector('.session-card')?.textContent).toContain('Déjà réservée');

    click(harness, page, 'Semaine');
    expect(page.querySelector('.week-slots .creneau.choisi')?.textContent).toContain('Déjà réservée');
    http.expectNone('/api/sessions');
  });

  async function open(url: string, sessions: ScheduleSession[], role?: string) {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url, Schedule);
    const auth = http.expectOne('/api/auth/session');
    if (role) {
      auth.flush({ id: 1, firstName: 'Camille', role, mustChangePassword: false });
    } else {
      auth.flush(null, { status: 401, statusText: 'Unauthorized' });
    }
    http.expectOne('/api/sessions').flush(sessions);
    await harness.fixture.whenStable();
    harness.detectChanges();
    return { harness, page: harness.routeNativeElement as HTMLElement };
  }

  function session(id: number, startsAt: string, activityType: ScheduleSession['activityType'] = 'Aquabike'): ScheduleSession {
    return {
      id, startsAt, activityType, maxParticipants: 5, remainingPlaces: 5, status: 'Scheduled',
      cancellationReason: null, isBooked: false, bookingBlockReason: null, singleSessionPrice: null,
    };
  }

  function button(page: HTMLElement, name: string): HTMLButtonElement {
    const match = Array.from(page.querySelectorAll('button')).find(
      (candidate) => (candidate.getAttribute('aria-label') ?? candidate.textContent?.trim()) === name,
    );
    if (!match) throw new Error(`Bouton introuvable : ${name}`);
    return match;
  }

  function click(harness: RouterTestingHarness, page: HTMLElement, name: string): void {
    button(page, name).click();
    harness.detectChanges();
  }
});
