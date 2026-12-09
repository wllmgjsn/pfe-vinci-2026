using backend.Contracts.Justificatifs;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace backend.Services;

public enum JustificatifDecisionStatus { Decided, NotFound, AlreadyDecided, ReservationNotLate }

public sealed record JustificatifProof(byte[] Content, string ContentType);

public sealed class JustificatifService(AppDbContext db, SessionService sessionService, TimeProvider? timeProvider = null)
{
    public const int MaxProofBytes = 5 * 1024 * 1024;
    public const int MaxCommentLength = 500;

    public static readonly IReadOnlySet<string> AllowedContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "application/pdf", "image/jpeg", "image/png" };

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    // A new booking reuses the reservation row, so a previous justification must go.
    public static async Task RemoveForReservationAsync(
        AppDbContext db, int clientId, int sessionId, CancellationToken cancellationToken)
    {
        var existing = await db.Justificatifs.FindAsync([clientId, sessionId], cancellationToken);
        if (existing is not null)
        {
            db.Justificatifs.Remove(existing);
        }
    }

    // The file is never selected here: only whether one exists.
    public async Task<List<JustificatifResponse>> ListAsync(bool pendingOnly, CancellationToken cancellationToken)
    {
        var query = db.Justificatifs.AsNoTracking().AsQueryable();
        if (pendingOnly)
        {
            query = query.Where(j => j.Accepted == null);
        }

        return await query
            .OrderBy(j => j.SubmittedAt)
            .Select(j => new JustificatifResponse(
                j.ClientId,
                j.Reservation.Client.FirstName + " " + j.Reservation.Client.LastName,
                j.SessionId,
                j.Reservation.Session.StartsAt,
                j.Reservation.Session.ActivityType.ToString(),
                j.Comment,
                j.Proof != null,
                j.ProofContentType,
                j.SubmittedAt,
                j.ReviewedAt,
                j.Accepted))
            .ToListAsync(cancellationToken);
    }

    public async Task<JustificatifProof?> GetProofAsync(
        int clientId, int sessionId, CancellationToken cancellationToken)
    {
        var item = await db.Justificatifs.AsNoTracking()
            .Where(j => j.ClientId == clientId && j.SessionId == sessionId && j.Proof != null)
            .Select(j => new { j.Proof, j.ProofContentType })
            .SingleOrDefaultAsync(cancellationToken);

        return item is null
            ? null
            : new JustificatifProof(item.Proof!, item.ProofContentType ?? "application/octet-stream");
    }

    // Client side (RGPD): removes the file but keeps the comment and the pending request.
    public async Task<bool> DeleteProofAsync(int clientId, int sessionId, CancellationToken cancellationToken)
    {
        var item = await db.Justificatifs.SingleOrDefaultAsync(
            j => j.ClientId == clientId && j.SessionId == sessionId, cancellationToken);
        if (item is null)
        {
            return false;
        }

        item.Proof = null;
        item.ProofContentType = null;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<JustificatifDecisionStatus> DecideAsync(
        int clientId, int sessionId, bool accepted, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);

        var justificatif = await db.Justificatifs
            .Include(j => j.Reservation).ThenInclude(r => r.Session)
            .SingleOrDefaultAsync(j => j.ClientId == clientId && j.SessionId == sessionId, cancellationToken);
        if (justificatif is null)
        {
            return JustificatifDecisionStatus.NotFound;
        }

        if (justificatif.Accepted is not null)
        {
            return JustificatifDecisionStatus.AlreadyDecided;
        }

        var reservation = justificatif.Reservation;
        if (reservation.Status != ReservationStatus.LateCancelled)
        {
            return JustificatifDecisionStatus.ReservationNotLate;
        }

        if (accepted)
        {
            var subscription = await sessionService.LockSubscriptionAsync(reservation.SubscriptionId, cancellationToken);
            subscription.SessionsUsed = Math.Max(0, subscription.SessionsUsed - 1);
            await db.Entry(subscription).Reference(s => s.Plan).LoadAsync(cancellationToken);
            if (subscription.Plan.ValidityDuration == 0 && subscription.Status == SubscriptionStatus.Expired)
            {
                // The credit is back: the one-off can be used again.
                subscription.Status = SubscriptionStatus.Active;
            }

            reservation.Status = ReservationStatus.Cancelled;
            await SubscriptionPeriod.RecomputeAfterCancellationAsync(db, subscription, cancellationToken);
        }

        justificatif.Accepted = accepted;
        justificatif.ReviewedAt = _timeProvider.GetUtcNow().UtcDateTime;
        // The file is not kept once the decision is made.
        justificatif.Proof = null;
        justificatif.ProofContentType = null;

        var session = reservation.Session;
        var sessionStart = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(session.StartsAt, DateTimeKind.Utc),
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels"));
        var label = $"la séance de {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm}";
        NotificationCenter.Notify(db, clientId, accepted
            ? $"Votre justificatif pour {label} a été accepté. Une séance vous a été restituée."
            : $"Votre justificatif pour {label} a été refusé. Aucune séance n’a été restituée.");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return JustificatifDecisionStatus.Decided;
    }
}
