using System.Data;
using System.Globalization;
using backend.Contracts.Closures;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

/// <summary>UC15, UC29, UC30 : périodes de fermeture du centre.</summary>
public class ClosureService
{
    public const int ReasonMaxLength = 255;
    private const int CancellationReasonMaxLength = 255;
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-BE");

    private readonly AppDbContext _db;
    private readonly SessionService _sessionService;

    public ClosureService(AppDbContext db, SessionService sessionService)
    {
        _db = db;
        _sessionService = sessionService;
    }

    /// <summary>Fermetures qui touchent l'année, triées par date de début.</summary>
    public Task<List<Closure>> GetByYearAsync(int year, CancellationToken cancellationToken)
    {
        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        return _db.Closures
            .AsNoTracking()
            .Where(c => c.StartDate <= last && c.EndDate >= first)
            .OrderBy(c => c.StartDate)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Séances programmées et pas encore commencées de la période, et leurs inscrits.</summary>
    public async Task<ClosureImpactResponse> GetImpactAsync(
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken)
    {
        var sessionIds = await SessionsToCancel(startDate, endDate).ToListAsync(cancellationToken);
        var clients = await _db.Reservations.CountAsync(
            r => sessionIds.Contains(r.SessionId) && r.Status != ReservationStatus.Cancelled && r.Status != ReservationStatus.LateCancelled,
            cancellationToken);
        return new ClosureImpactResponse(sessionIds.Count, clients);
    }

    /// <summary>
    /// Crée (id null) ou modifie une fermeture, puis annule dans la même transaction les séances
    /// programmées et pas encore commencées de la période. Les séances déjà annulées le restent.
    /// </summary>
    public async Task<SaveClosureResult> SaveAsync(
        int? id,
        ClosureRequest request,
        CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim();
        if (request.StartDate is not { } startDate || request.EndDate is not { } endDate)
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

        Closure? closure = null;
        if (id is not null)
        {
            closure = await _db.Closures.FindAsync([id.Value], cancellationToken);
            if (closure is null)
            {
                return new SaveClosureResult(SaveClosureStatus.NotFound);
            }
        }

        var overlap = await _db.Closures
            .AsNoTracking()
            .Where(c => c.Id != id && c.StartDate <= endDate && c.EndDate >= startDate)
            .OrderBy(c => c.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (overlap is not null)
        {
            return new SaveClosureResult(
                SaveClosureStatus.Conflict,
                Error: $"Cette période chevauche la fermeture « {overlap.Reason} » " +
                    $"du {overlap.StartDate.ToString("d MMMM yyyy", French)} au {overlap.EndDate.ToString("d MMMM yyyy", French)}.");
        }

        if (closure is null)
        {
            closure = new Closure();
            _db.Closures.Add(closure);
        }

        closure.StartDate = startDate;
        closure.EndDate = endDate;
        closure.Reason = reason;

        var cancellationReason = $"Fermeture : {reason}";
        if (cancellationReason.Length > CancellationReasonMaxLength)
        {
            cancellationReason = cancellationReason[..CancellationReasonMaxLength];
        }

        var sessionIds = await SessionsToCancel(startDate, endDate).ToListAsync(cancellationToken);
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

        // One staff notification for the whole closure.
        await NotificationCenter.NotifyStaffAsync(
            _db,
            $"Fermeture {(id is null ? "créée" : "modifiée")} du {startDate.ToString("d MMMM yyyy", French)} " +
            $"au {endDate.ToString("d MMMM yyyy", French)} ({reason}) : " +
            $"{cancelled} séance(s) annulée(s), {notified} inscrit(s) prévenu(s).",
            cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await SubscriptionPeriod.RefreshClosureDaysAsync(_db, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new SaveClosureResult(SaveClosureStatus.Saved, closure, cancelled, notified);
    }

    /// <summary>Supprime la fermeture. Les séances qu'elle avait annulées le restent.</summary>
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

    private IQueryable<int> SessionsToCancel(DateOnly startDate, DateOnly endDate)
    {
        var fromUtc = SessionGenerator.ToUtc(startDate, TimeOnly.MinValue);
        var toUtc = SessionGenerator.ToUtc(endDate.AddDays(1), TimeOnly.MinValue);
        var now = DateTime.UtcNow;
        return _db.Sessions
            .Where(s => s.Status == SessionStatus.Scheduled
                && s.StartsAt >= fromUtc
                && s.StartsAt < toUtc
                && s.StartsAt > now)
            .OrderBy(s => s.StartsAt)
            .Select(s => s.Id);
    }

    private static SaveClosureResult Invalid(string error) =>
        new(SaveClosureStatus.Invalid, Error: error);
}