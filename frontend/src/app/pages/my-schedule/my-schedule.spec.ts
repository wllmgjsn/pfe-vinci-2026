import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MySchedule } from './my-schedule';

describe('Mon planning', () => {
  let fixture: ComponentFixture<MySchedule>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [MySchedule],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(MySchedule);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('affiche le chargement puis regroupe les séances, leur nombre d’inscrits et les annulations', async () => {
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Chargement');

    http.expectOne('/api/sessions/mine').flush([
      {
        id: 1,
        activityType: 'Aquabike',
        startsAt: sessionAt(0, 10),
        status: 'Scheduled',
        maxParticipants: 8,
        registeredCount: 3,
      },
      {
        id: 2,
        activityType: 'Aquagym',
        startsAt: sessionAt(0, 11),
        status: 'Cancelled',
        maxParticipants: 10,
        registeredCount: 2,
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.querySelectorAll('.schedule-day')).toHaveLength(1);
    expect(page.querySelectorAll('.session-card')).toHaveLength(2);
    expect(page.textContent).toContain('3 / 8 inscrits');
    expect(page.textContent).toContain('2 / 10 inscrits');
    expect(page.querySelector('.cancelled-badge')?.textContent).toContain('Annulée');
    expect(page.querySelector('.capacity-fill')?.getAttribute('style')).toContain('37.5%');
  });

  it('affiche un état vide et permet de naviguer vers la semaine suivante', async () => {
    const page = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/sessions/mine').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.querySelector('.empty-state')?.textContent).toContain('Aucune séance cette semaine');

    page.querySelector<HTMLButtonElement>('.week-navigation button:last-child')!.click();
    fixture.detectChanges();
    expect(page.querySelector('.empty-state')?.textContent).toContain('Aucune séance cette semaine');
  });

  it('affiche une erreur explicite si le planning ne peut pas être chargé', async () => {
    const page = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/sessions/mine').flush(
      { error: 'failed' },
      { status: 500, statusText: 'Server Error' },
    );
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.querySelector('[role="alert"]')?.textContent)
      .toContain('Impossible de charger votre planning');
  });

  function sessionAt(dayOffset: number, hour: number): string {
    const parts = new Intl.DateTimeFormat('fr-CA', {
      timeZone: 'Europe/Brussels',
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
    }).formatToParts(new Date());
    const year = Number(parts.find((part) => part.type === 'year')?.value);
    const month = Number(parts.find((part) => part.type === 'month')?.value);
    const day = Number(parts.find((part) => part.type === 'day')?.value);
    const date = new Date(Date.UTC(year, month - 1, day, hour));
    date.setUTCDate(date.getUTCDate() - ((date.getUTCDay() + 6) % 7) + dayOffset);
    return date.toISOString();
  }
});
