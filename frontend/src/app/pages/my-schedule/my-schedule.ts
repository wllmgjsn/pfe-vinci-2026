import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  CoachScheduleApi,
  CoachScheduleSession,
} from '../../core/coach-schedule-api.service';

interface ScheduleDay {
  date: Date;
  dateKey: string;
  sessions: CoachScheduleSession[];
}

const SESSION_DATE_FORMATTER = new Intl.DateTimeFormat('fr-CA', {
  timeZone: 'Europe/Brussels',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
});

function sessionDateKey(value: Date): string {
  const parts = SESSION_DATE_FORMATTER.formatToParts(value);
  const year = parts.find((part) => part.type === 'year')?.value;
  const month = parts.find((part) => part.type === 'month')?.value;
  const day = parts.find((part) => part.type === 'day')?.value;
  return `${year}-${month}-${day}`;
}

function mondayOfCurrentWeek(): Date {
  const [year, month, day] = sessionDateKey(new Date()).split('-').map(Number);
  const monday = new Date(Date.UTC(year, month - 1, day));
  monday.setUTCDate(monday.getUTCDate() - ((monday.getUTCDay() + 6) % 7));
  return monday;
}

function addDays(date: Date, count: number): Date {
  const result = new Date(date);
  result.setUTCDate(result.getUTCDate() + count);
  return result;
}

function dateKey(date: Date): string {
  return date.toISOString().slice(0, 10);
}

/** UC39 : consulter les séances qui lui sont attribuées. */
@Component({
  imports: [DatePipe],
  templateUrl: './my-schedule.html',
  styleUrl: './my-schedule.css',
})
export class MySchedule implements OnInit {
  private readonly scheduleApi = inject(CoachScheduleApi);

  protected readonly sessions = signal<CoachScheduleSession[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly week = signal(0);
  protected readonly weekStart = computed(() => {
    const start = mondayOfCurrentWeek();
    start.setUTCDate(start.getUTCDate() + this.week() * 7);
    return start;
  });
  protected readonly days = computed<ScheduleDay[]>(() =>
    Array.from({ length: 7 }, (_, index) => {
      const date = addDays(this.weekStart(), index);
      const key = dateKey(date);
      return {
        date,
        dateKey: key,
        sessions: this.sessions()
          .filter((session) => sessionDateKey(new Date(session.startsAt)) === key)
          .sort((a, b) => a.startsAt.localeCompare(b.startsAt)),
      };
    }).filter((day) => day.sessions.length > 0),
  );

  protected readonly activityLabels: Record<CoachScheduleSession['activityType'], string> = {
    Aquabike: 'Aquabike',
    Aquagym: 'Aquagym',
    Aquapower: 'Aquapower',
  };

  async ngOnInit(): Promise<void> {
    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getMine()));
    } catch (error) {
      this.error.set(error instanceof HttpErrorResponse && error.status === 401
        ? 'Reconnectez-vous pour consulter votre planning.'
        : 'Impossible de charger votre planning. Réessayez dans un instant.');
    } finally {
      this.loading.set(false);
    }
  }

  protected changeWeek(delta: number): void {
    this.week.update((week) => week + delta);
  }

  protected registeredRatio(session: CoachScheduleSession): number {
    return session.maxParticipants > 0
      ? Math.min(session.registeredCount / session.maxParticipants, 1) * 100
      : 0;
  }
}
