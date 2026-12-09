using System.Data;
using System.Globalization;
using backend.Contracts.Closures;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

/// <summary>UC15, UC29, UC30, UC42: periods when the centre or an activity is closed.</summary>
public class ClosureService
{
    public const int ReasonMaxLength = 255;
    private const int CancellationReasonMaxLength = 255;
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-BE");
    private static readonly ActivityType[] AllActivities = Enum.GetValues<ActivityType>();

    private readonly AppDbContext _db;
    private readonly SessionService _sessionService;

    public ClosureService(AppDbContext db, SessionService sessionService)
    {
        _db = db;
        _sessionService = sessionService;
    }

    /// <summary>Closures that overlap the year, sorted by start date.</summary>
    public Task<List<Closure>> GetByYearAsync(int year, CancellationToken cancellationToken)
    {
        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        return _db.Closures
            .AsNoTracking()
            .Where(c => c.StartDate <= last && c.EndDate >= first)
            .OrderBy(c => c.StartDate)
            .ThenBy(c => c.ActivityType)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Scheduled sessions in the period that have yet to start, and their participants.
    /// An empty activity list or a list of all activities covers the entire centre.
    /// </summary>
    public async Task<ClosureImpactResponse> GetImpactAsync(
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyList<ActivityType>? activities,
        CancellationToken cancellationToken)
    {
        var sessionIds = await SessionsToCancel(startDate, endDate, Scope(Targets(activities)))
            .ToListAsync(cancellationToken);
        var clients = await _db.Reservations.CountAsync(
            r => sessionIds.Contains(r.SessionId) && r.Status != ReservationStatus.Cancelled && r.Status != ReservationStatus.LateCancelled,
            cancellationToken);
        return new ClosureImpactResponse(sessionIds.Count, clients);
    }

    /// <summary>
    /// Creates a centre-wide closure if no activities or all activities are selected, or one closure per activity,
    /// in the same transaction.
    /// </summary>
    public Task<SaveClosureResult> CreateAsync(CreateClosuresRequest request, CancellationToken cancellationToken)
    {
        if (request.ActivityTypes?.Any(a => !Enum.IsDefined(a)) == true)
        {
            return Task.FromResult(Invalid("Activité inconnue."));
        }

        return SaveAsync(
            null, request.StartDate, request.EndDate, request.Reason, Targets(request.ActivityTypes), cancellationToken);
    }

    /// <summary>Updates one closure, including its activity. A null activity means the entire centre.</summary>
    public Task<SaveClosureResult> UpdateAsync(int id, ClosureRequest request, CancellationToken cancellationToken)
    {
        if (request.ActivityType is { } activity && !Enum.IsDefined(activity))
        {
            return Task.FromResult(Invalid("Activité inconnue."));
        }

        return SaveAsync(
            id, request.StartDate, request.EndDate, request.Reason, [request.ActivityType], cancellationToken);
    }

    /// <summary>
    /// Saves one closure per target and cancels scheduled sessions within the same transaction
    /// for the affected activities and dates, provided the sessions have yet to start. Existing cancellations are preserved.
    /// </summary>
    private async Task<SaveClosureResult> SaveAsync(
        int? id,
        DateOnly? requestedStart,
        DateOnly? requestedEnd,
        string? requestedReason,
        IReadOnlyList<ActivityType?> targets,
        CancellationToken cancellationToken)
    {
        var reason = requestedReason?.Trim();
        if (requestedStart is not { } startDate || requestedEnd is not { } endDate)
        {
            return Invalid("Les dates de début et de fin sont obligatoires.");
        }

        if (startDate > endDate)
        {
            return Invalid("La date de début doit précéder ou égaler la date de fin.");
        }

        if (string.IsNullOrEmpty(reason) || reason.Length > ReasonMaxLength)
        {
            return Invalid($"La raison est obligatoire ({ReasonMaxLength} caractères maximum).");
        }

        if (endDate < SessionGenerator.TodayInBrussels())
        {
            return Invalid("Une fermeture ne peut pas se terminer dans le passé.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        Closure? existing = null;
        if (id is not null)
        {
            existing = await _db.Closures.FindAsync([id.Value], cancellationToken);
            if (existing is null)
            {
                return new SaveClosureResult(SaveClosureStatus.NotFound);
            }
        }

        foreach (var target in targets)
        {
            var overlap = await _db.Closures
                .AsNoTracking()
                .Where(c => c.Id != id && c.StartDate <= endDate && c.EndDate >= startDate
                    && (target == null || c.ActivityType == null || c.ActivityType == target))
                .OrderBy(c => c.StartDate)
                .FirstOrDefaultAsync(cancellationToken);
            if (overlap is not null)
            {
                return new SaveClosureResult(SaveClosureStatus.Conflict, Error: ConflictMessage(target, overlap));
            }
        }

        var closures = new List<Closure>();
        foreach (var target in targets)
        {
            var closure = existing ?? new Closure();
            if (existing is null)
            {
                _db.Closures.Add(closure);
            }

            closure.StartDate = startDate;
            closure.EndDate = endDate;
            closure.Reason = reason;
            closure.ActivityType = target;
            closures.Add(closure);
        }

        var cancellationReason = $"Fermeture : {reason}";
        if (cancellationReason.Length > CancellationReasonMaxLength)
        {
            cancellationReason = cancellationReason[..CancellationReasonMaxLength];
        }

        var sessionIds = await SessionsToCancel(startDate, endDate, Scope(targets)).ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var cancelled = 0;
        var notified = 0;
        foreach (var sessionId in sessionIds)
        {
            var session = await _sessionService.LockSessionAsync(sessionId, cancellationToken);
            if (session is null || session.Status != SessionStatus.Scheduled || session.StartsAt <= now)
            {
                continue;
            }

            notified += await _sessionService.CancelLoadedSessionAsync(session, cancellationReason, cancellationToken);
            cancelled++;
        }

        await NotificationCenter.NotifyStaffAsync(
            _db,
            $"Fermeture {(id is null ? "créée" : "modifiée")} ({ScopeLabel(targets)}) " +
            $"du {startDate.ToString("d MMMM yyyy", French)} au {endDate.ToString("d MMMM yyyy", French)} ({reason}) : " +
            $"{cancelled} séance(s) annulée(s), {notified} inscrit(s) concerné(s).",
            cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await SubscriptionPeriod.RefreshClosureDaysAsync(_db, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _sessionService.SendPendingEmailsAsync();

        return new SaveClosureResult(SaveClosureStatus.Saved, closures, cancelled, notified);
    }

    /// <summary>Deletes the closure. Sessions it cancelled remain cancelled.</summary>
    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var closure = await _db.Closures.FindAsync([id], cancellationToken);
        if (closure is null)
        {
            return false;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        _db.Closures.Remove(closure);
        await _db.SaveChangesAsync(cancellationToken);
        await SubscriptionPeriod.RefreshClosureDaysAsync(_db, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Returns a single null target for the entire centre if no activities or all activities are requested, otherwise one target per activity.</summary>
    private static IReadOnlyList<ActivityType?> Targets(IReadOnlyList<ActivityType>? activities)
    {
        var distinct = (activities ?? []).Distinct().Order().ToList();
        return distinct.Count == 0 || AllActivities.All(distinct.Contains)
            ? [null]
            : distinct.Select(a => (ActivityType?)a).ToList();
    }

    /// <summary>Activities whose sessions are cancelled. A null value means all activities.</summary>
    private static IReadOnlyList<ActivityType>? Scope(IReadOnlyList<ActivityType?> targets) =>
        targets.Any(t => t is null) ? null : targets.Select(t => t!.Value).ToList();

    private static string ScopeLabel(IReadOnlyList<ActivityType?> targets) =>
        Scope(targets) is { } activities ? string.Join(", ", activities) : "tout le centre";

    private static string ConflictMessage(ActivityType? target, Closure overlap)
    {
        var existing = $"« {overlap.Reason} », du {overlap.StartDate.ToString("d MMMM yyyy", French)} " +
            $"au {overlap.EndDate.ToString("d MMMM yyyy", French)}";
        if (overlap.ActivityType is null)
        {
            return $"Cette période chevauche une fermeture de tout le centre ({existing}).";
        }

        return target is null
            ? $"Cette période chevauche une fermeture existante pour l’{overlap.ActivityType} ({existing}). " +
                "Créez plutôt une fermeture par activité."
            : $"Cette période chevauche une fermeture existante pour cette activité ({existing}).";
    }

    private IQueryable<int> SessionsToCancel(
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyList<ActivityType>? activities)
    {
        var fromUtc = SessionGenerator.ToUtc(startDate, TimeOnly.MinValue);
        var toUtc = SessionGenerator.ToUtc(endDate.AddDays(1), TimeOnly.MinValue);
        var now = DateTime.UtcNow;
        var sessions = _db.Sessions
            .Where(s => s.Status == SessionStatus.Scheduled
                && s.StartsAt >= fromUtc
                && s.StartsAt < toUtc
                && s.StartsAt > now);
        if (activities is not null)
        {
            sessions = sessions.Where(s => activities.Contains(s.ActivityType));
        }

        return sessions.OrderBy(s => s.StartsAt).Select(s => s.Id);
    }

    private static SaveClosureResult Invalid(string error) =>
        new(SaveClosureStatus.Invalid, Error: error);
}
