import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, RouterOutlet } from '@angular/router';
import { ResetPassword } from './reset-password';

@Component({
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
class TestHost {}

describe('ResetPassword', () => {
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TestHost],
      providers: [
        provideRouter([{ path: 'reinitialiser-mot-de-passe', component: ResetPassword }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => http.verify());

  it('reads the email token, confirms both passwords and submits the reset', async () => {
    const fixture = TestBed.createComponent(TestHost);
    fixture.detectChanges();
    await router.navigateByUrl('/reinitialiser-mot-de-passe#token=protected-token');
    fixture.detectChanges();
    await fixture.whenStable();
    expect(router.url).toBe('/reinitialiser-mot-de-passe');

    const page = fixture.nativeElement as HTMLElement;
    const password = page.querySelector<HTMLInputElement>('input[name="password"]')!;
    const confirmation = page.querySelector<HTMLInputElement>('input[name="confirmPassword"]')!;
    password.value = 'nouveau-secret';
    password.dispatchEvent(new Event('input'));
    confirmation.value = 'nouveau-secret';
    confirmation.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    page.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));

    const request = http.expectOne('/api/auth/password-reset/confirm');
    expect(request.request.body).toEqual({
      token: 'protected-token',
      password: 'nouveau-secret',
      confirmPassword: 'nouveau-secret',
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'Vous pouvez maintenant vous connecter',
    );
  });

  it('displays the expired-link recovery path when the API rejects a token', async () => {
    const fixture = TestBed.createComponent(TestHost);
    fixture.detectChanges();
    await router.navigateByUrl('/reinitialiser-mot-de-passe#token=expired-token');
    fixture.detectChanges();
    await fixture.whenStable();

    const page = fixture.nativeElement as HTMLElement;
    const password = page.querySelector<HTMLInputElement>('input[name="password"]')!;
    const confirmation = page.querySelector<HTMLInputElement>('input[name="confirmPassword"]')!;
    password.value = 'nouveau-secret';
    password.dispatchEvent(new Event('input'));
    confirmation.value = 'nouveau-secret';
    confirmation.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    page.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    http.expectOne('/api/auth/password-reset/confirm').flush(
      { error: 'invalid' },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(page.textContent).toContain('Lien invalide ou expiré');
    expect(page.querySelector('a[href="/mot-de-passe-oublie"]')).not.toBeNull();
  });

  it('shows an explicit message for a missing token', async () => {
    const fixture = TestBed.createComponent(TestHost);
    fixture.detectChanges();
    await router.navigateByUrl('/reinitialiser-mot-de-passe');
    fixture.detectChanges();
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Lien invalide ou expiré');
    http.expectNone('/api/auth/password-reset/confirm');
  });
});
