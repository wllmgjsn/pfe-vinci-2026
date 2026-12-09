import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import { Ui } from '../../core/ui.service';
import { ProfilePage } from './profile-page';

describe('ProfilePage client anonymization', () => {
  let fixture: ComponentFixture<ProfilePage>;
  let http: HttpTestingController;
  let ui: { confirmer: ReturnType<typeof vi.fn>; afficher: ReturnType<typeof vi.fn> };
  let router: Router;

  beforeEach(() => {
    ui = {
      confirmer: vi.fn().mockResolvedValue(true),
      afficher: vi.fn(),
    };
    TestBed.configureTestingModule({
      imports: [ProfilePage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: {
                has: (name: string) => name === 'id',
                get: () => '42',
              },
            },
          },
        },
        { provide: Ui, useValue: ui },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
  });

  afterEach(() => http.verify());

  it('confirms, anonymizes and returns to client search on success', async () => {
    await loginAsAdmin();
    await renderClient();

    const page = fixture.nativeElement as HTMLElement;
    const button = page.querySelector<HTMLButtonElement>('.anonymize')!;
    expect(button.textContent).toContain('Supprimer le client');
    button.click();
    await fixture.whenStable();

    expect(ui.confirmer).toHaveBeenCalledWith(
      expect.stringContaining('Cette action est irréversible'),
      true,
    );
    const request = http.expectOne({ method: 'DELETE', url: '/api/clients/42' });
    request.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect(ui.afficher).toHaveBeenCalledWith(
      'Le client a été désactivé et ses données personnelles anonymisées.',
    );
    expect(router.navigateByUrl).toHaveBeenCalledWith('/search-client');
  });

  it('shows blockers returned by the backend and does not redirect', async () => {
    await loginAsAdmin();
    await renderClient();

    (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.anonymize')!.click();
    await fixture.whenStable();
    http.expectOne({ method: 'DELETE', url: '/api/clients/42' }).flush({
      code: 'anonymization_blocked',
      blockers: [{ code: 'future_reservations', count: 2 }],
    }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent)
      .toContain('2 éléments : réservation(s) future(s)');
    expect(router.navigateByUrl).not.toHaveBeenCalled();
  });

  async function loginAsAdmin(): Promise<void> {
    const login = firstValueFrom(TestBed.inject(AccountApi).login({
      email: 'admin@example.com',
      password: 'secret',
    }));
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      id: 1,
      firstName: 'Admin',
      role: 'Admin',
      mustChangePassword: false,
    });
    await login;
  }

  async function renderClient(): Promise<void> {
    fixture = TestBed.createComponent(ProfilePage);
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/clients/42' }).flush({
      id: 42,
      firstName: 'Camille',
      lastName: 'Dupont',
      email: 'camille@example.com',
      phoneNumber: null,
      birthDate: null,
      address: null,
      createdAt: '2026-12-01T10:00:00Z',
    });
    await fixture.whenStable();
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/clients/42/subscriptions' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
  }
});
