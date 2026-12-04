import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ScheduleApi } from './schedule-api.service';

describe('ScheduleApi', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends an attendance update for a session participant', () => {
    TestBed.inject(ScheduleApi).updateAttendance(17, 5, 'Present').subscribe();

    const request = http.expectOne('/api/sessions/17/participants/5/attendance');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ status: 'Present' });

    request.flush(null, { status: 204, statusText: 'No Content' });
  });
});
