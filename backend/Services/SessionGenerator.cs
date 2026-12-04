using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public sealed class SessionGenerator(AppDbContext db, ILogger<SessionGenerator> logger)
{
    // Time slots are in Belgian local time, sessions are stored in UTC.
    // The conversion handles summer/winter time (18:30 stays 18:30 all year).
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    /// Creates one session per time slot for each day between from and to (inclusive).
    /// Sessions that already exist are skipped, so it can safely be called several times.
    public async Task<int> GenerateAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var slots = await db.TimeSlots.AsNoTracking().ToListAsync(cancellationToken);

        var fromUtc = ToUtc(from, TimeOnly.MinValue);
        var toUtc = ToUtc(to.AddDays(1), TimeOnly.MinValue);

        // Sessions already generated in this period: (time slot, start) pairs
        var existing = (await db.Sessions
                .Where(s => s.TimeSlotId != null && s.StartsAt >= fromUtc && s.StartsAt < toUtc)
                .Select(s => new { s.TimeSlotId, s.StartsAt })
                .ToListAsync(cancellationToken))
            .Select(s => (s.TimeSlotId!.Value, s.StartsAt))
            .ToHashSet();

        var now = DateTime.UtcNow;
        var created = 0;

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            foreach (var slot in slots.Where(s => s.DayOfWeek == date.DayOfWeek))
            {
                var startsAt = ToUtc(date, slot.StartTime);

                if (startsAt <= now || existing.Contains((slot.Id, startsAt)))
                {
                    continue;   // already started or already generated
                }

                db.Sessions.Add(new Session
                {
                    ActivityType = slot.ActivityType,
                    StartsAt = startsAt,
                    TimeSlotId = slot.Id,
                    CoachId = slot.DefaultCoachId   // null for now, no coaches yet
                });
                created++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("{Count} séances générées du {From} au {To}.", created, from, to);
        return created;
    }

    public static DateOnly TodayInBrussels() => DateInBrussels(DateTime.UtcNow);

    public static DateOnly DateInBrussels(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, Brussels));

    private static DateTime ToUtc(DateOnly date, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time, DateTimeKind.Unspecified), Brussels);
}