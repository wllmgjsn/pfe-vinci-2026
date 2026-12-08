import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { StaffAccounts } from './staff-accounts';
import { AccountApi } from '../../core/account-api.service';
import { Ui } from '../../core/ui.service';

describe('StaffAccounts', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [StaffAccounts],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: Ui,
          useValue: {
            confirmer: vi.fn().mockResolvedValue(true),
            afficher: vi.fn(),
          },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('disables the action for the currently connected admin account', async () => {
    const login = firstValueFrom(TestBed.inject(AccountApi).login({
      email: 'admin@example.com',
      password: 'password',
    }));
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({
      id: 8,
      firstName: 'Valérie',
      role: 'Admin',
      mustChangePassword: false,
    });
    await login;

    const fixture = TestBed.createComponent(StaffAccounts);
    fixture.detectChanges();
    http.expectOne('/api/staff-accounts').flush([{
      id: 8,
      firstName: 'Valérie',
      lastName: 'Admin',
      email: 'admin@example.com',
      role: 'Admin',
      isActive: true,
      mustChangePassword: false,
      createdAt: '2026-12-07T17:00:00Z',
    }]);
    await fixture.whenStable();
    fixture.detectChanges();

    const button = (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLButtonElement>('tbody button')!;
    expect(button.disabled).toBe(true);
    button.click();
    http.expectNone({ method: 'PUT', url: '/api/staff-accounts/8/status' });
  });

  it('creates a staff account and displays its one-time temporary password', async () => {
    const fixture = TestBed.createComponent(StaffAccounts);
    fixture.detectChanges();
    http.expectOne('/api/staff-accounts').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const form = page.querySelector('form')!;
    for (const [name, value] of Object.entries({
      firstName: 'Camille',
      lastName: 'Dupont',
      email: 'camille@example.com',
    })) {
      const input = form.elements.namedItem(name) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input', { bubbles: true }));
      input.dispatchEvent(new Event('change', { bubbles: true }));
    }
    await fixture.whenStable();
    fixture.detectChanges();
    form.dispatchEvent(new Event('submit', { cancelable: true }));

    const request = http.expectOne({ method: 'POST', url: '/api/staff-accounts' });
    expect(request.request.body).toEqual({
      firstName: 'Camille',
      lastName: 'Dupont',
      email: 'camille@example.com',
      role: 'Student',
    });
    request.flush({
      account: {
        id: 8,
        firstName: 'Camille',
        lastName: 'Dupont',
        email: 'camille@example.com',
        role: 'Student',
        isActive: true,
        mustChangePassword: true,
        createdAt: '2026-12-07T17:00:00Z',
      },
      temporaryPassword: 'temporary-secret',
    }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.querySelector('output')?.textContent).toContain('temporary-secret');
    expect(page.textContent).toContain('Camille Dupont');
  });

  it('reactivates a disabled account after confirmation', async () => {
    const fixture = TestBed.createComponent(StaffAccounts);
    fixture.detectChanges();
    http.expectOne('/api/staff-accounts').flush([{
      id: 8,
      firstName: 'Camille',
      lastName: 'Dupont',
      email: 'camille@example.com',
      role: 'Student',
      isActive: false,
      mustChangePassword: false,
      createdAt: '2026-12-07T17:00:00Z',
    }]);
    await fixture.whenStable();
    fixture.detectChanges();

    (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLButtonElement>('tbody button')!
      .click();
    await fixture.whenStable();

    const request = http.expectOne({
      method: 'PUT',
      url: '/api/staff-accounts/8/status',
    });
    expect(request.request.body).toEqual({ isActive: true });
    request.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).querySelector('tbody')?.textContent)
      .toContain('Actif');
  });
});
