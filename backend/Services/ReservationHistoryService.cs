using backend.Contracts.Reservations;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public sealed class ReservationHistoryService(AppDbContext db)
{
    public Task<List<ReservationHistoryResponse>> GetUpcomingForClientAsync(
        int clientId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        return db.Reservations
            .AsNoTracking()
            .Where(reservation =>
                reservation.ClientId == clientId &&
                reservation.Status == ReservationStatus.Confirmed &&
                reservation.Session.Status == SessionStatus.Scheduled &&
                reservation.Session.StartsAt > now)
            .OrderBy(reservation => reservation.Session.StartsAt)
            .Select(reservation => new ReservationHistoryResponse(
                reservation.SessionId,
                reservation.Session.StartsAt,
                reservation.Session.ActivityType,
                reservation.Status,
                reservation.Subscription.Plan.Name))
            .ToListAsync(cancellationToken);
    }

    public Task<List<ReservationHistoryResponse>> GetForClientAsync(
        int clientId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        return db.Reservations
            .AsNoTracking()
            .Where(reservation =>
                reservation.ClientId == clientId &&
                (reservation.Status == ReservationStatus.Cancelled || reservation.Status == ReservationStatus.LateCancelled ||
                 reservation.Session.StartsAt <= now))
            .OrderByDescending(reservation => reservation.Session.StartsAt)
            .Select(reservation => new ReservationHistoryResponse(
                reservation.SessionId,
                reservation.Session.StartsAt,
                reservation.Session.ActivityType,
                reservation.Status,
                reservation.Subscription.Plan.Name,
                db.Justificatifs
                    .Where(j => j.ClientId == reservation.ClientId && j.SessionId == reservation.SessionId)
                    .Select(j => j.Accepted)
                    .FirstOrDefault(),
                db.Justificatifs.Any(j => j.ClientId == reservation.ClientId && j.SessionId == reservation.SessionId),
                db.Justificatifs.Any(j => j.ClientId == reservation.ClientId && j.SessionId == reservation.SessionId
                    && j.Proof != null)))
            .ToListAsync(cancellationToken);
    }
}
