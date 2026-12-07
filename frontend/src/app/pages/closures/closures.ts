import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, ElementRef, inject, OnInit, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Closure, ClosureApi } from '../../core/closure-api.service';
import { Ui } from '../../core/ui.service';
import { BlockedRange, DateRange, RangeCalendar } from '../../shared/range-calendar/range-calendar';

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function todayKey(): string {
  const today = new Date();
  return `${today.getFullYear()}-${pad(today.getMonth() + 1)}-${pad(today.getDate())}`;
}

/** UC15, UC29, UC30 : définir, modifier et supprimer les périodes de fermeture. */
@Component({
  selector: 'app-closures',
  imports: [DatePipe, FormsModule, RangeCalendar],
  templateUrl: './closures.html',
  styles: [
    ':host { display: block; width: 100%; }',
    'dialog h2 { margin-top: 0; }',
    '.passee { background: #e8e8e8; color: var(--gris); }',
  ],
})
export class Closures implements OnInit {
  private readonly closureApi = inject(ClosureApi);
  private readonly ui = inject(Ui);
  private readonly formDialog = viewChild.required<ElementRef<HTMLDialogElement>>('formDialog');

  private readonly currentYear = new Date().getFullYear();
  private readonly nextYearClosures = signal<Closure[]>([]);

  protected readonly year = signal(this.currentYear);
  protected readonly closures = signal<Closure[]>([]);
  protected readonly loading = signal(true);
  protected readonly pending = signal(false);
  protected readonly editingId = signal<number | null>(null);
  protected readonly formError = signal('');
  protected readonly formOpen = signal(false);

  protected range: DateRange = { start: null, end: null };
  protected reason = '';

  /** On ne crée pas de fermeture pour une année déjà passée. */
  protected readonly canAdd = computed(() => this.year() >= this.currentYear);
  /** Début : dans l'année choisie, pas dans le passé. Fin : au plus le 31 janvier suivant. */
  protected readonly calendarMin = computed(() =>
    this.year() === this.currentYear ? todayKey() : `${this.year()}-01-01`,
  );
  protected readonly calendarStartMax = computed(() => `${this.year()}-12-31`);
  protected readonly calendarMax = computed(() => `${this.year() + 1}-01-31`);
  /** Fermetures de l'année choisie et de la suivante, sauf celle en cours de modification. */
  protected readonly blocked = computed<BlockedRange[]>(() => {
    const editingId = this.editingId();
    const seen = new Set<number>();
    return [...this.closures(), ...this.nextYearClosures()].filter(
      (c) => c.id !== editingId && !seen.has(c.id) && seen.add(c.id),
    );
  });

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  protected async changeYear(delta: number): Promise<void> {
    this.year.update((y) => y + delta);
    await this.load();
  }

  protected isPast(closure: Closure): boolean {
    return closure.endDate < todayKey();
  }

  protected create(): void {
    this.openForm(null, null, null, '');
  }

  protected edit(closure: Closure): void {
    this.openForm(closure.id, closure.startDate, closure.endDate, closure.reason);
  }

  protected closeForm(): void {
    this.formDialog().nativeElement.close();
  }

  protected async save(): Promise<void> {
    const { start, end } = this.range;
    if (this.pending() || !start || !end) return;
    const id = this.editingId();
    const request = { startDate: start, endDate: end, reason: this.reason.trim() };

    this.pending.set(true);
    this.formError.set('');
    try {
      const impact = await firstValueFrom(this.closureApi.impact(request.startDate, request.endDate));
      if (
        impact.sessions > 0 &&
        !(await this.ui.confirmer(
          `${impact.sessions} séance(s) seront annulées et ${impact.clients} inscrit(s) notifié(s) et remboursé(s). Continuer ?`,
          true,
        ))
      ) {
        return;
      }

      const result = await firstValueFrom(
        id === null ? this.closureApi.create(request) : this.closureApi.update(id, request),
      );
      this.closeForm();
      this.ui.afficher(
        result.cancelledSessions > 0
          ? `Fermeture enregistrée. ${result.cancelledSessions} séance(s) annulée(s), ${result.notifiedClients} inscrit(s) notifié(s).`
          : 'Fermeture enregistrée.',
      );
      await this.load();
    } catch (error) {
      const message = this.errorMessage(error as HttpErrorResponse);
      this.formError.set(message);
      this.ui.afficher(message, true);
    } finally {
      this.pending.set(false);
    }
  }

  protected async remove(closure: Closure): Promise<void> {
    if (this.pending()) return;
    if (
      !(await this.ui.confirmer(
        `Supprimer la fermeture « ${closure.reason} » ? Les séances déjà annulées ne seront pas rétablies.`,
        true,
      ))
    ) {
      return;
    }

    this.pending.set(true);
    try {
      await firstValueFrom(this.closureApi.delete(closure.id));
      this.ui.afficher('Fermeture supprimée.');
      await this.load();
    } catch (error) {
      this.ui.afficher(this.errorMessage(error as HttpErrorResponse), true);
    } finally {
      this.pending.set(false);
    }
  }

  private openForm(id: number | null, start: string | null, end: string | null, reason: string): void {
    this.editingId.set(id);
    this.range = { start, end };
    this.reason = reason;
    this.formError.set('');
    this.formOpen.set(true);
    this.formDialog().nativeElement.showModal();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      const [closures, nextYear] = await Promise.all([
        firstValueFrom(this.closureApi.getByYear(this.year())),
        firstValueFrom(this.closureApi.getByYear(this.year() + 1)),
      ]);
      this.closures.set(closures);
      this.nextYearClosures.set(nextYear);
    } catch (error) {
      this.closures.set([]);
      this.nextYearClosures.set([]);
      this.ui.afficher(this.errorMessage(error as HttpErrorResponse), true);
    } finally {
      this.loading.set(false);
    }
  }

  private errorMessage(error: HttpErrorResponse): string {
    const validationMessages = Object.values(error.error?.errors ?? {}).flat();
    return (
      error.error?.error ??
      validationMessages[0] ??
      'L’opération a échoué. Réessayez dans un instant.'
    );
  }
}
