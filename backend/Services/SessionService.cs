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
    => await _db.Sessions
        .Select(s => new ScheduleSessionResponse(
            s.Id,
            s.ActivityType.ToString(),  
            s.StartsAt,
            s.MaxParticipants,
            s.MaxParticipants - s.Reservations.Count(r => r.Status != ReservationStatus.Cancelled),
            s.Status.ToString(),
            s.CancellationReason))
        .ToListAsync();

    public async Task<List<SessionParticipantResponse>?> GetParticipants(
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
                reservation.Status.ToString()))
            .ToListAsync(cancellationToken);
    }

}