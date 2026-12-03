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

}