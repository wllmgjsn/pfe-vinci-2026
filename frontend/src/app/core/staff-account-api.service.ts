import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export type StaffAccountRole = 'Admin' | 'Student';

export interface StaffAccount {
  id: number;
  firstName: string;
  lastName: string;
  email: string;
  role: StaffAccountRole;
  isActive: boolean;
  mustChangePassword: boolean;
  createdAt: string;
}

export interface CreateStaffAccountRequest {
  firstName: string;
  lastName: string;
  email: string;
  role: StaffAccountRole;
}

export interface CreatedStaffAccount {
  account: StaffAccount;
  temporaryPassword: string;
}

@Injectable({ providedIn: 'root' })
export class StaffAccountApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/staff-accounts';

  list(): Observable<StaffAccount[]> {
    return this.http.get<StaffAccount[]>(this.baseUrl);
  }

  create(request: CreateStaffAccountRequest): Observable<CreatedStaffAccount> {
    return this.http.post<CreatedStaffAccount>(this.baseUrl, request);
  }

  updateStatus(id: number, isActive: boolean): Observable<void> {
    return this.http.put<void>(`${this.baseUrl}/${id}/status`, { isActive });
  }
}
