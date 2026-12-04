using backend.Data;
using backend.Models;
using backend.Contracts.ScheduledSessions;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public class SessionService
{
    private readonly AppDbContext _db;
    public SessionService(AppDbContext db) { _db = db; }

    public async Task<List<ScheduleSessionResponse>> GetSchedule()
    => await (
        from s in _db.Sessions
        orderby s.StartsAt
        let reservedPlaces = s.Reservations.Count(r => r.Status != ReservationStatus.Cancelled)
        let remainingPlaces = s.MaxParticipants - reservedPlaces
        select new ScheduleSessionResponse(
            s.Id,
            s.ActivityType.ToString(),
            s.StartsAt,
            s.MaxParticipants,
            remainingPlaces > 0 ? remainingPlaces : 0,
            s.Status.ToString(),
            s.CancellationReason))
        .ToListAsync();

    public async Task<List<SessionParticipantResponse>?> GetParticipantsAsync(
        int sessionId,
        CancellationToken cancellationToken)
    {
        var sessionExists = await _db.Sessions
            .AnyAsync(session => session.Id == sessionId, cancellationToken);

        if (!sessionExists)
        {
            return null;
        }

        return await _db.Reservations
            .AsNoTracking()
            .Where(reservation =>
                reservation.SessionId == sessionId &&
                reservation.Status != ReservationStatus.Cancelled)
            .OrderBy(reservation => reservation.Client.LastName)
            .ThenBy(reservation => reservation.Client.FirstName)
            .Select(reservation => new SessionParticipantResponse(
                reservation.ClientId,
                reservation.Client.FirstName,
                reservation.Client.LastName,
                reservation.Status.ToString(),
                reservation.Subscription.Plan.Name,
                reservation.Subscription.Status.ToString()))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> UpdateAttendanceAsync(
        int sessionId,
        int clientId,
        AttendanceStatus status,
        CancellationToken cancellationToken)
    {
        var reservationStatus = status switch
        {
            AttendanceStatus.Present => ReservationStatus.Present,
            AttendanceStatus.Absent => ReservationStatus.Absent,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Invalid attendance status.")
        };

        var reservation = await _db.Reservations
            .SingleOrDefaultAsync(
                reservation =>
                    reservation.SessionId == sessionId &&
                    reservation.ClientId == clientId &&
                    reservation.Status != ReservationStatus.Cancelled,
                cancellationToken);

        if (reservation is null)
        {
            return false;
        }

        reservation.Status = reservationStatus;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}