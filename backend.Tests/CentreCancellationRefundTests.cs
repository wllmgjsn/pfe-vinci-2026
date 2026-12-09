using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class CentreCancellationRefundTests
{
    [Fact]
    public async Task OneOffIsRefundedWithoutGivingTheCreditBack()
    {
        await using var db = CreateDatabase();
        var (session, subscription) = await SeedAsync(db, validityDuration: 0, sessionsUsed: 1);

        var result = await new SessionService(db).CancelSessionAsync(session.Id, "Panne", default);

        Assert.Equal(CancelSessionStatus.Cancelled, result.Status);
        Assert.Equal(SubscriptionStatus.Refunded, subscription.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Contains("Vous serez bientôt remboursé(e)", db.Notifications.Single(n => n.RecipientId == subscription.ClientId).Message);
    }

    [Fact]
    public async Task PackGetsItsCreditBackAsBefore()
    {
        await using var db = CreateDatabase();
        var (session, subscription) = await SeedAsync(db, validityDuration: 5, sessionsUsed: 1);

        await new SessionService(db).CancelSessionAsync(session.Id, "Panne", default);

        Assert.NotEqual(SubscriptionStatus.Refunded, subscription.Status);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.DoesNotContain("remboursé(e)", db.Notifications.Single(n => n.RecipientId == subscription.ClientId).Message);
    }

    [Fact]
    public async Task RemovingAClientFromAOneOffStillGivesTheCreditBack()
    {
        await using var db = CreateDatabase();
        var (session, subscription) = await SeedAsync(db, validityDuration: 0, sessionsUsed: 1);

        var removal = await new SessionService(db).RemoveClientFromSessionAsync(
            session.Id, subscription.ClientId, default);

        Assert.Equal(RemoveClientFromSessionStatus.Removed, removal.Status);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.NotEqual(SubscriptionStatus.Refunded, subscription.Status);
    }

    private static async Task<(Session Session, Subscription Subscription)> SeedAsync(
        AppDbContext db, int validityDuration, int sessionsUsed)
    {
        var plan = new SubscriptionPlan
        {
            Name = "Plan",
            ActivityType = ActivityType.Aquabike,
            Price = 10,
            SessionCount = validityDuration == 0 ? 1 : 10,
            ValidityDuration = validityDuration,
            DurationUnit = DurationUnit.Week
        };
        var session = new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = DateTime.UtcNow.AddDays(10)
        };
        var startDate = SessionGenerator.TodayInBrussels().AddDays(-1);
        var subscription = new Subscription
        {
            Client = new User { Role = Role.Client, FirstName = "Client", LastName = "Test" },
            Plan = plan,
            SessionsUsed = sessionsUsed,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online,
            StartDate = startDate,
            EndDate = validityDuration == 0 ? null : SubscriptionPeriod.ComputeEndDate(plan, startDate)
        };
        db.Sessions.Add(session);
        db.Reservations.Add(new Reservation
        {
            Client = subscription.Client,
            Session = session,
            Subscription = subscription
        });
        await db.SaveChangesAsync();
        return (session, subscription);
    }

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
}
