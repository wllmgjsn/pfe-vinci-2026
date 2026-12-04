using backend.Contracts.ScheduledSessions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public class SessionService(AppDbContext db)
{
    public async Task<List<ScheduleSessionResponse>> GetSchedule()
    {
        var occupied = OccupiedPlaces(db.Reservations);
        return await db.Sessions
            .Select(s => new ScheduleSessionResponse(
                s.Id,
                s.ActivityType.ToString(),
                s.StartsAt,
                s.MaxParticipants,
                s.MaxParticipants - occupied.Count(r => r.SessionId == s.Id),
                s.Status.ToString(),
                s.CancellationReason))
            .ToListAsync();
    }

    internal static IQueryable<Reservation> OccupiedPlaces(IQueryable<Reservation> reservations) =>
        reservations.Where(r => r.Status != ReservationStatus.Cancelled);
}
