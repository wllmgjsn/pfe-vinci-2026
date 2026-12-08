using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

// The closed days, which do not count in the validity of a pack. Closures never overlap.
public sealed class ClosureCalendar(IReadOnlyCollection<Closure> closures)
{
    public static async Task<ClosureCalendar> LoadAsync(AppDbContext db, CancellationToken cancellationToken) =>
        new(await db.Closures.AsNoTracking().ToListAsync(cancellationToken));

    // Every closed day of the period pushes its end by one day, including the days thus added.
    public DateOnly Extend(DateOnly startDate, DateOnly endDate)
    {
        var extended = endDate;
        while (true)
        {
            var next = endDate.AddDays(CountDays(startDate, extended));
            if (next == extended)
            {
                return extended;
            }

            extended = next;
        }
    }

    private int CountDays(DateOnly from, DateOnly to) =>
        closures.Sum(closure => Math.Max(0,
            Math.Min(to.DayNumber, closure.EndDate.DayNumber)
            - Math.Max(from.DayNumber, closure.StartDate.DayNumber) + 1));
}
