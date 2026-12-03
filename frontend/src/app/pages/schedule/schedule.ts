import { DatePipe, TitleCasePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Activity, ScheduleApi, ScheduleSession } from '../../core/schedule-api.service';

/** Une journée de l'horaire et ses séances, triées par heure. */
interface ScheduleDay {
  date: Date;
  sessions: ScheduleSession[];
}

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
  imports: [DatePipe, TitleCasePipe],
  templateUrl: './schedule.html',
  styles: [
  ':host { display: block; width: 100%; }',
  'h2::first-letter { text-transform: uppercase; }',
],
})
export class Schedule implements OnInit {
  private readonly scheduleApi = inject(ScheduleApi);

  protected readonly sessions = signal<ScheduleSession[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly week = signal(0);
  protected readonly activities: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];
  protected readonly activity = signal<Activity>('Aquabike');

  protected readonly weekStart = computed(() =>
    addDays(startOfWeek(new Date()), this.week() * 7),
  );

  protected readonly days = computed<ScheduleDay[]>(() =>
    Array.from({ length: 7 }, (_, i) => addDays(this.weekStart(), i))
      .map((date) => ({
        date,
        sessions: this.sessions()
        .filter((s) => s.activityType === this.activity() && isSameDay(new Date(s.startsAt), date))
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
}