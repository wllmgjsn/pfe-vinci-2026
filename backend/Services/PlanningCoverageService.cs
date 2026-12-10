using backend.Contracts.Planning;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

/// <summary>
/// UC46: the planning must hold sessions, scheduled or cancelled, at least up to today + the booking horizon,
/// so that clients can book that far ahead.
/// </summary>
public class PlanningCoverageService(AppDbContext db, TimeProvider timeProvider)
{
    /// <summary>Common end of every reminder, used to recognise one already sent today.</summary>
    public static readonly string ReminderEnding =
        $"Générez la suite pour que les clients puissent réserver jusqu’à {BookingService.MaxMonthsAhead} mois à l’avance.";

    public async Task<PlanningCoverageResponse> GetCoverageAsync(CancellationToken cancellationToken)
    {
        var lastStart = await db.Sessions.MaxAsync(s => (DateTime?)s.StartsAt, cancellationToken);
        var coveredUntil = lastStart is { } start ? SessionGenerator.DateInBrussels(start) : (DateOnly?)null;
        var requiredUntil = Today().AddMonths(BookingService.MaxMonthsAhead);
        return new PlanningCoverageResponse(coveredUntil, requiredUntil, coveredUntil >= requiredUntil);
    }

    /// <summary>
    /// Text shared by the admin notification and the warning banner.
    /// </summary>
    public static string ReminderMessage(DateOnly? coveredUntil) =>
        (coveredUntil is { } date
            ? $"Le planning est généré jusqu’au {date:dd'/'MM'/'yyyy}. "
            : "Aucune séance n’est générée. ")
        + ReminderEnding;

    /// <summary>
    /// Notifies the admins when the planning does not reach far enough, at most once per Brussels day.
    /// Returns true when a notification was added and saved.
    /// </summary>
    public async Task<bool> NotifyAdminsIfInsufficientAsync(CancellationToken cancellationToken)
    {
        var coverage = await GetCoverageAsync(cancellationToken);
        if (coverage.IsSufficient)
        {
            return false;
        }

        var today = Today();
        var dayStart = SessionGenerator.ToUtc(today, TimeOnly.MinValue);
        var dayEnd = SessionGenerator.ToUtc(today.AddDays(1), TimeOnly.MinValue);
        var alreadySent = await db.Notifications.AnyAsync(
            n => n.Message.EndsWith(ReminderEnding) && n.CreatedAt >= dayStart && n.CreatedAt < dayEnd,
            cancellationToken);
        if (alreadySent)
        {
            return false;
        }

        await NotificationCenter.NotifyAdminsAsync(db, ReminderMessage(coverage.CoveredUntil), cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var added in db.ChangeTracker.Entries<Notification>().Where(e => e.State == EntityState.Added))
        {
            added.Entity.CreatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private DateOnly Today() => SessionGenerator.DateInBrussels(timeProvider.GetUtcNow().UtcDateTime);
}
