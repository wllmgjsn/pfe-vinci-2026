import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, inject, OnInit, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Activity } from '../../core/schedule-api.service';
import { DayOfWeek, TimeSlot, TimeSlotApi } from '../../core/time-slot-api.service';
import { Ui } from '../../core/ui.service';

/** UC13 : gérer les créneaux de la semaine type. */
@Component({
  selector: 'app-time-slots',
  imports: [FormsModule],
  templateUrl: './time-slots.html',
  styles: [':host { display: block; width: 100%; }', 'dialog h2 { margin-top: 0; }'],
})
export class TimeSlots implements OnInit {
  private readonly timeSlotApi = inject(TimeSlotApi);
  private readonly ui = inject(Ui);
  private readonly formDialog = viewChild.required<ElementRef<HTMLDialogElement>>('formDialog');
  private readonly deleteDialog = viewChild.required<ElementRef<HTMLDialogElement>>('deleteDialog');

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

  protected async changeActivity(activity: Activity): Promise<void> {
    this.activity.set(activity);
    await this.load();
  }

  protected dayLabel(day: DayOfWeek): string {
    return this.days.find((d) => d.value === day)?.label ?? day;
  }

  protected create(): void {
    this.openForm(null, 'Monday', '18:30');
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
      await firstValueFrom(
        id === null ? this.timeSlotApi.create(request) : this.timeSlotApi.update(id, request),
      );
      this.closeForm();
      this.ui.afficher('Créneau enregistré.');
      await this.load();
    } catch (error) {
      this.formError.set(this.errorMessage(error as HttpErrorResponse));
    } finally {
      this.pending.set(false);
    }
  }

  protected askDelete(slot: TimeSlot): void {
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
      this.closeDelete();
      this.ui.afficher('Créneau supprimé.');
      await this.load();
    } catch (error) {
      this.closeDelete();
      this.ui.afficher(this.errorMessage(error as HttpErrorResponse), true);
    } finally {
      this.pending.set(false);
    }
  }

  private openForm(id: number | null, day: DayOfWeek, hour: string): void {
    this.editingId.set(id);
    this.day = day;
    this.hour = hour;
    this.formError.set('');
    this.formDialog().nativeElement.showModal();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.slots.set(await firstValueFrom(this.timeSlotApi.getAll(this.activity())));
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
