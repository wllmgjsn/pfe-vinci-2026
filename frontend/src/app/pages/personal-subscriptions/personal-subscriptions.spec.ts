import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import { PersonalSubscriptions } from './personal-subscriptions';

describe('Abonnements du client', () => {
  let fixture: ComponentFixture<PersonalSubscriptions>;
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
      imports: [PersonalSubscriptions],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    restoreDialogMethod('showModal', showModalDescriptor);
    restoreDialogMethod('close', closeDescriptor);
  });

  it('réserve le bouton de prolongation à l’administrateur', async () => {
    await loginAs('Student');
    await renderClientSubscriptions([activePack]);

    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('Prolonger l’abonnement');
  });

  it('permet à l’admin de prolonger un pack et actualise la date sans toucher à la file', async () => {
    await loginAs('Admin');
    await renderClientSubscriptions([activePack, oneOff]);
    const page = fixture.nativeElement as HTMLElement;

    const buttons = Array.from(page.querySelectorAll<HTMLButtonElement>('.extend-button'));
    expect(buttons).toHaveLength(1);
    expect(buttons[0].textContent).toContain('Prolonger');
    expect(buttons[0].textContent).not.toContain('Prolonger l’abonnement');
    expect(buttons[0].querySelector('svg')).not.toBeNull();
    buttons[0].click();
    fixture.detectChanges();

    const dialog = page.querySelector<HTMLDialogElement>('dialog[open]')!;
    expect(dialog.textContent).toContain('Date de fin actuelle');
    expect(dialog.querySelector<HTMLInputElement>('#extension-end-date')?.min).toBe('2027-01-02');

    const endDate = dialog.querySelector<HTMLInputElement>('#extension-end-date')!;
    endDate.value = '2027-02-01';
    endDate.dispatchEvent(new Event('input'));
    const reason = dialog.querySelector<HTMLTextAreaElement>('#extension-reason')!;
    reason.value = 'Congés';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    dialog.querySelector<HTMLButtonElement>('.accent')!.click();
    const request = http.expectOne({
      method: 'PUT',
      url: '/api/clients/42/subscriptions/1/extend',
    });
    expect(request.request.body).toEqual({ newEndDate: '2027-02-01', reason: 'Congés' });
    request.flush({ ...activePack, endDate: '2027-02-01' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(page.querySelector('dialog[open]')).toBeNull();
    expect(page.textContent).toContain('Abonnement prolongé jusqu’au 1 février 2027.');
    expect(page.querySelector('.extension-notice svg')).not.toBeNull();
    expect(page.querySelectorAll('.extend-button')).toHaveLength(1);
  });

  it('affiche séparément les séances restantes du pack mixte', async () => {
    await renderClientSubscriptions([{
      ...activePack,
      activityBalances: [
        { activityType: 'Aquabike', sessionCount: 5, remainingSessions: 3 },
        { activityType: 'Aquapower', sessionCount: 5, remainingSessions: 4 },
      ],
    }]);
    const page = fixture.nativeElement as HTMLElement;

    expect(page.querySelector('.carte h2')?.textContent).toContain('Aquabike + Aquapower');
    expect(page.querySelector('.activity-balances')?.textContent).toContain('3/5 séances Aquabike');
    expect(page.querySelector('.activity-balances')?.textContent).toContain('4/5 séances Aquapower');
  });

  it('permet à l’admin de modifier les compteurs d’un pack mixte séparément', async () => {
    await loginAs('Admin');
    const mixedPack = {
      ...activePack,
      sessionCount: 10,
      remainingSessions: 5,
      activityBalances: [
        { activityType: 'Aquabike', sessionCount: 5, remainingSessions: 3 },
        { activityType: 'Aquapower', sessionCount: 5, remainingSessions: 2 },
      ],
    };
    await renderClientSubscriptions([mixedPack]);
    const page = fixture.nativeElement as HTMLElement;
    Array.from(page.querySelectorAll<HTMLButtonElement>('.carte button'))
      .find((button) => button.textContent?.includes('Modifier'))!
      .click();
    fixture.detectChanges();

    const dialog = page.querySelector<HTMLDialogElement>('dialog[aria-labelledby="manage-title"]')!;
    const bikeCount = dialog.querySelector<HTMLInputElement>('[name="sessionsUsed-Aquabike"]')!;
    const powerCount = dialog.querySelector<HTMLInputElement>('[name="sessionsUsed-Aquapower"]')!;
    bikeCount.value = '3';
    powerCount.value = '4';
    dialog.querySelector<HTMLFormElement>('form')!
      .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    const update = http.expectOne({
      method: 'PUT',
      url: '/api/clients/42/subscriptions/1',
    });
    expect(update.request.body).toEqual({
      sessionsUsed: 7,
      secondarySessionsUsed: 4,
      startDate: '2026-12-01',
      endDate: '2027-01-01',
      reason: '',
    });
    update.flush(null, { status: 204, statusText: 'No Content' });
    await Promise.resolve();
    http.expectOne({ method: 'GET', url: '/api/clients/42/subscriptions' }).flush([mixedPack]);
    await fixture.whenStable();
  });

  async function loginAs(role: string): Promise<void> {
    const login = firstValueFrom(
      TestBed.inject(AccountApi).login({ email: `${role.toLowerCase()}@example.com`, password: 'secret' }),
    );
    http.expectOne({ method: 'POST', url: '/api/auth/login' }).flush({ firstName: 'Sam', role });
    await login;
  }

  async function renderClientSubscriptions(subscriptions: object[]): Promise<void> {
    fixture = TestBed.createComponent(PersonalSubscriptions);
    fixture.componentRef.setInput('clientId', 42);
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/clients/42/subscriptions' }).flush(subscriptions);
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

const activePack = {
  id: 1,
  activityType: 'Aquabike',
  planName: '10 séances · 5 semaines',
  status: 'Active',
  startDate: '2026-12-01',
  endDate: '2027-01-01',
  sessionCount: 10,
  remainingSessions: 7,
};

const oneOff = {
  ...activePack,
  id: 2,
  planName: 'Séance unique',
  startDate: '2026-12-06',
  endDate: '2026-12-06',
  sessionCount: 1,
  remainingSessions: 1,
};
