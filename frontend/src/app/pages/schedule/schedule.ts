import { DatePipe } from '@angular/common';
import {
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import { STAFF_ROLES } from '../../core/staff.guard';
import {
  Activity,
  ScheduleApi,
  ScheduleSession,
  SessionParticipant,
} from '../../core/schedule-api.service';

/** Une journée de l'horaire et ses séances, triées par heure. */
interface ScheduleDay {
  date: Date;
  sessions: ScheduleSession[];
}

const SUBSCRIPTION_STATUS_LABELS: Readonly<Record<string, string>> = {
  PendingPayment: 'En attente de paiement',
  Upcoming: 'À venir',
  Active: 'Actif',
  Expired: 'Expiré',
};

function startOfWeek(date: Date): Date {
  const monday = new Date(date.getFullYear(), date.getMonth(), date.getDate());
  monday.setDate(monday.getDate() - ((monday.getDay() + 6) % 7));
  return monday;
}

function addDays(date: Date, days: number): Date {
  const result = new Date(date);
  result.setDate(result.getDate() + days);
  return result;
}

function isSameDay(a: Date, b: Date): boolean {
  return (
    a.getFullYear() === b.getFullYear() &&
    a.getMonth() === b.getMonth() &&
    a.getDate() === b.getDate()
  );
}

/** UC03 : consulter l'horaire et les places restantes. */
@Component({
  imports: [DatePipe],
  templateUrl: './schedule.html',
  styleUrl: './schedule.css',
})
export class Schedule implements OnInit {
  private readonly scheduleApi = inject(ScheduleApi);
  private readonly accountApi = inject(AccountApi);
  private readonly participantsDialog =
    viewChild<ElementRef<HTMLDialogElement>>('participantsDialog');
  private requestSequence = 0;

  private readonly openParticipantsDialog = effect(() => {
    const dialog = this.participantsDialog()?.nativeElement;
    if (dialog && !dialog.open) dialog.showModal();
  });

  protected readonly sessions = signal<ScheduleSession[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly week = signal(0);
  protected readonly activities: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];
  protected readonly activity = signal<Activity>('Aquabike');
  protected readonly canViewParticipants = computed(() =>
    STAFF_ROLES.includes(this.accountApi.current()?.role ?? ''),
  );
  protected readonly selectedSession = signal<ScheduleSession | null>(null);
  protected readonly participants = signal<SessionParticipant[]>([]);
  protected readonly participantsLoading = signal(false);
  protected readonly participantsError = signal('');

  protected readonly weekStart = computed(() => addDays(startOfWeek(new Date()), this.week() * 7));

  protected readonly days = computed<ScheduleDay[]>(() =>
    Array.from({ length: 7 }, (_, i) => addDays(this.weekStart(), i))
      .map((date) => ({
        date,
        sessions: this.sessions()
          .filter(
            (s) => s.activityType === this.activity() && isSameDay(new Date(s.startsAt), date),
          )
          .sort((a, b) => a.startsAt.localeCompare(b.startsAt)),
      }))
      .filter((day) => day.sessions.length > 0),
  );

  async ngOnInit(): Promise<void> {
    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getSchedule()));
    } catch {
      this.error.set("Impossible de charger l'horaire. Réessayez dans un instant.");
    } finally {
      this.loading.set(false);
    }
  }

  protected changeWeek(delta: number): void {
    this.week.update((w) => w + delta);
  }

  protected viewParticipants(session: ScheduleSession): void {
    this.selectedSession.set(session);
    void this.loadParticipants(session);
  }

  protected retryParticipants(): void {
    const session = this.selectedSession();
    if (session) void this.loadParticipants(session);
  }

  protected closeParticipants(): void {
    const dialog = this.participantsDialog()?.nativeElement;
    if (dialog?.open) dialog.close();
    else this.clearParticipantsDialog();
  }

  protected closeOnBackdrop(event: MouseEvent): void {
    if (event.target === this.participantsDialog()?.nativeElement) {
      this.closeParticipants();
    }
  }

  protected onParticipantsDialogClosed(): void {
    this.clearParticipantsDialog();
  }

  protected remainingPlaces(session: ScheduleSession): number {
    return Math.max(session.maxParticipants - this.participants().length, 0);
  }

  protected scheduleRemainingPlaces(session: ScheduleSession): number {
    return Math.max(session.remainingPlaces, 0);
  }

  protected subscriptionStatusLabel(status: string): string {
    return SUBSCRIPTION_STATUS_LABELS[status] ?? status;
  }

  private async loadParticipants(session: ScheduleSession): Promise<void> {
    const requestId = ++this.requestSequence;
    this.participants.set([]);
    this.participantsError.set('');
    this.participantsLoading.set(true);

    try {
      const participants = await firstValueFrom(this.scheduleApi.getParticipants(session.id));
      if (requestId === this.requestSequence) this.participants.set(participants);
    } catch (error) {
      if (requestId === this.requestSequence) {
        this.participantsError.set(
          error instanceof HttpErrorResponse && error.status === 404
            ? 'Cette séance est introuvable.'
            : 'Les participants n’ont pas pu être chargés. Réessaie dans un instant.',
        );
      }
    } finally {
      if (requestId === this.requestSequence) this.participantsLoading.set(false);
    }
  }

  private clearParticipantsDialog(): void {
    this.requestSequence++;
    this.selectedSession.set(null);
    this.participants.set([]);
    this.participantsLoading.set(false);
    this.participantsError.set('');
  }
}
