using backend.Contracts.ScheduledSessions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public class SessionService(AppDbContext db)
{
    public async Task<List<ScheduleSessionResponse>> GetSchedule(
        int? clientId = null, CancellationToken cancellationToken = default)
    {
        var occupied = OccupiedPlaces(db.Reservations);
        var sessions = await db.Sessions
            .Select(s => new
            {
                s.Id,
                s.ActivityType,
                s.StartsAt,
                s.MaxParticipants,
                RemainingPlaces = s.MaxParticipants - occupied.Count(r => r.SessionId == s.Id),
                s.Status,
                s.CancellationReason,
                IsBooked = clientId != null
                    && occupied.Any(r => r.ClientId == clientId && r.SessionId == s.Id)
            })
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var subscriptions = clientId is int id
            ? await BookingService.ActiveSubscriptions(db, id, SessionGenerator.DateInBrussels(now))
                .AsNoTracking().ToListAsync(cancellationToken)
            : [];

        return sessions.Select(s =>
        {
            BookingFailure? reason = null;
            if (clientId != null && !s.IsBooked && s.Status == SessionStatus.Scheduled && s.RemainingPlaces > 0)
            {
                reason = s.StartsAt <= now
                    ? BookingFailure.DeadlinePassed
                    : BookingService.FindSubscription(subscriptions, s.ActivityType,
                        SessionGenerator.DateInBrussels(s.StartsAt)).Failure;
            }

            return new ScheduleSessionResponse(s.Id, s.ActivityType.ToString(), s.StartsAt,
                s.MaxParticipants, s.RemainingPlaces, s.Status.ToString(), s.CancellationReason,
                s.IsBooked, reason?.ToString());
        }).ToList();
    }

    internal static IQueryable<Reservation> OccupiedPlaces(IQueryable<Reservation> reservations) =>
        reservations.Where(r => r.Status != ReservationStatus.Cancelled);
}
