import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, inject, OnInit, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Activity } from '../../core/schedule-api.service';
import { DayOfWeek, TimeSlot, TimeSlotApi } from '../../core/time-slot-api.service';
import { Ui } from '../../core/ui.service';
import { TypicalWeek, TypicalWeekSpot } from './typical-week/typical-week';

/**
 * UC13: manage time slots in the typical week. Slots of every activity are loaded so the calendar
 * can show when the pool is taken by another activity.
 */
@Component({
  selector: 'app-time-slots',
  imports: [FormsModule, TypicalWeek],
  templateUrl: './time-slots.html',
  styles: [':host { display: block; width: 100%; }', 'dialog h2 { margin-top: 0; }'],
})
export class TimeSlots implements OnInit {
  private readonly timeSlotApi = inject(TimeSlotApi);
  private readonly ui = inject(Ui);
  private readonly formDialog = viewChild.required<ElementRef<HTMLDialogElement>>('formDialog');
  private readonly deleteDialog = viewChild.required<ElementRef<HTMLDialogElement>>('deleteDialog');
  private readonly addButton = viewChild.required<ElementRef<HTMLButtonElement>>('addButton');
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private focusAfterClose: number | null = null;

  protected readonly activities: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];
  protected readonly days: { value: DayOfWeek; label: string }[] = [
    { value: 'Monday', label: 'Lundi' },
    { value: 'Tuesday', label: 'Mardi' },
    { value: 'Wednesday', label: 'Mercredi' },
    { value: 'Thursday', label: 'Jeudi' },
    { value: 'Friday', label: 'Vendredi' },
    { value: 'Saturday', label: 'Samedi' },
    { value: 'Sunday', label: 'Dimanche' },
  ];

  protected readonly activity = signal<Activity>('Aquabike');
  protected readonly slots = signal<TimeSlot[]>([]);
  protected readonly loading = signal(true);
  protected readonly pending = signal(false);
  protected readonly editingId = signal<number | null>(null);
  protected readonly formError = signal('');
  protected readonly toDelete = signal<TimeSlot | null>(null);

  protected day: DayOfWeek = 'Monday';
  protected hour = '18:30';

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  protected changeActivity(activity: Activity): void {
    this.activity.set(activity);
  }

  protected dayLabel(day: DayOfWeek): string {
    return this.days.find((d) => d.value === day)?.label ?? day;
  }

  protected create(): void {
    this.openForm(null, 'Monday', '18:30');
  }

  /** Opens the form for an empty spot clicked in the typical week. */
  protected createAt(spot: TypicalWeekSpot): void {
    this.openForm(null, spot.day, spot.hour);
  }

  protected edit(slot: TimeSlot): void {
    this.openForm(slot.id, slot.dayOfWeek, slot.startTime.slice(0, 5));
  }

  protected closeForm(): void {
    this.formDialog().nativeElement.close();
  }

  protected async save(): Promise<void> {
    if (this.pending()) return;
    const id = this.editingId();
    const request = { activityType: this.activity(), dayOfWeek: this.day, startTime: this.hour };

    this.pending.set(true);
    this.formError.set('');
    try {
      const saved = await firstValueFrom(
        id === null ? this.timeSlotApi.create(request) : this.timeSlotApi.update(id, request),
      );
      this.slots.update((slots) =>
        id === null ? [...slots, saved] : slots.map((s) => (s.id === saved.id ? saved : s)),
      );
      this.focusAfterClose = saved.id;
      this.closeForm();
      this.ui.afficher('Créneau enregistré.');
    } catch (error) {
      this.formError.set(this.errorMessage(error as HttpErrorResponse));
    } finally {
      this.pending.set(false);
    }
  }

  protected askDelete(slot: TimeSlot): void {
    this.focusAfterClose = slot.id;
    this.toDelete.set(slot);
    this.deleteDialog().nativeElement.showModal();
  }

  protected closeDelete(): void {
    this.deleteDialog().nativeElement.close();
  }

  protected async confirmDelete(): Promise<void> {
    const slot = this.toDelete();
    if (!slot || this.pending()) return;

    this.pending.set(true);
    try {
      await firstValueFrom(this.timeSlotApi.delete(slot.id));
      this.slots.update((slots) => slots.filter((s) => s.id !== slot.id));
      this.focusAfterClose = null;
      this.closeDelete();
      this.ui.afficher('Créneau supprimé.');
    } catch (error) {
      this.closeDelete();
      this.ui.afficher(this.errorMessage(error as HttpErrorResponse), true);
    } finally {
      this.pending.set(false);
    }
  }

  /**
   * Gives focus back to the slot handled by the closed dialog, or to « Ajouter un créneau » when there is none,
   * without scrolling the page.
   */
  protected restoreFocus(): void {
    const id = this.focusAfterClose;
    setTimeout(() => {
      const slot = id === null ? null : this.host.querySelector<HTMLElement>(`[data-creneau="${id}"]`);
      (slot ?? this.addButton().nativeElement).focus({ preventScroll: true });
    });
  }

  private openForm(id: number | null, day: DayOfWeek, hour: string): void {
    this.focusAfterClose = id;
    this.editingId.set(id);
    this.day = day;
    this.hour = hour;
    this.formError.set('');
    this.formDialog().nativeElement.showModal();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      const lists = await Promise.all(this.activities.map((a) => firstValueFrom(this.timeSlotApi.getAll(a))));
      this.slots.set(lists.flat());
    } catch (error) {
      this.slots.set([]);
      this.ui.afficher(this.errorMessage(error as HttpErrorResponse), true);
    } finally {
      this.loading.set(false);
    }
  }

  private errorMessage(error: HttpErrorResponse): string {
    return error.status === 409
      ? (error.error?.error ?? 'Ce créneau chevauche un autre créneau.')
      : 'L’opération a échoué. Réessayez dans un instant.';
  }
}
