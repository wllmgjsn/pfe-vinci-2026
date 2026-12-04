using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public class SubscriptionService
{
    private readonly AppDbContext _db;
    public SubscriptionService(AppDbContext db) { _db = db; }

    // Current subscriptions only: not expired, not past their end date, with sessions left.
    public async Task<List<SubscriptionResponse>> GetCurrentAsync(int clientId, CancellationToken cancellationToken = default)
    {
        var today = SessionGenerator.TodayInBrussels();

        return await _db.Subscriptions
            .AsNoTracking()
            .Where(s => s.ClientId == clientId
                && s.Status != SubscriptionStatus.Expired
                && (s.EndDate == null || s.EndDate >= today)
                && s.SessionsUsed < s.Plan.SessionCount)
            .OrderBy(s => s.StartDate == null)
            .ThenBy(s => s.StartDate)
            .ThenBy(s => s.PurchasedAt)
            .Select(s => new SubscriptionResponse(
                s.Id,
                s.Plan.ActivityType,
                s.Plan.Name,
                s.Status,
                s.StartDate,
                s.EndDate,
                s.Plan.SessionCount,
                s.Plan.SessionCount - s.SessionsUsed))
            .ToListAsync(cancellationToken);
    }
}
