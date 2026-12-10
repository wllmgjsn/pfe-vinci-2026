using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

/// <summary>
/// The closed days, which do not count in the validity of a pack. A closure without activity closes
/// every activity. The closures of one activity, plus those of the whole centre, never overlap.
/// </summary>
public sealed class ClosureCalendar(IReadOnlyCollection<Closure> closures)
{
    public static async Task<ClosureCalendar> LoadAsync(AppDbContext db, CancellationToken cancellationToken) =>
        new(await db.Closures.AsNoTracking().ToListAsync(cancellationToken));

    // Every closed day of the period pushes its end by one day, including the days thus added.
    public DateOnly Extend(ActivityType activity, DateOnly startDate, DateOnly endDate) =>
        Extend([activity], startDate, endDate);

    public DateOnly Extend(
        IReadOnlyCollection<ActivityType> activities, DateOnly startDate, DateOnly endDate)
    {
        var closed = closures
            .Where(c => c.ActivityType is null || activities.Contains(c.ActivityType.Value))
            .ToList();
        var extended = endDate;
        while (true)
        {
            var next = endDate.AddDays(CountDays(closed, startDate, extended));
            if (next == extended)
            {
                return extended;
            }

            extended = next;
        }
    }

    private static int CountDays(IEnumerable<Closure> closed, DateOnly from, DateOnly to) =>
        closed.Sum(closure => Math.Max(0,
            Math.Min(to.DayNumber, closure.EndDate.DayNumber)
            - Math.Max(from.DayNumber, closure.StartDate.DayNumber) + 1));
}
