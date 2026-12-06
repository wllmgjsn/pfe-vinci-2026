using backend.Data;
using backend.Contracts.Subscriptions;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class SubscriptionServiceTests
{
    private static readonly DateOnly Today = SessionGenerator.TodayInBrussels();

    [Fact]
    public async Task FirstPackIsActivatedTodayOncePaid()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pending = await AddPendingAsync(db, client, plan);

        var result = await new SubscriptionService(db).ConfirmPaymentAsync(pending.Id);

        Assert.Equal(PaymentConfirmationStatus.Activated, result.Status);
        Assert.Equal(SubscriptionStatus.Active, pending.Status);
        Assert.Equal(Today, pending.StartDate);
        Assert.Equal(Today.AddDays(35), pending.EndDate);
    }

    [Fact]
    public async Task PackBoughtDuringAnActiveOneIsQueued()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        await AddActiveAsync(db, client, plan, sessionsUsed: 3);
        var pending = await AddPendingAsync(db, client, plan);

        var result = await new SubscriptionService(db).ConfirmPaymentAsync(pending.Id);

        Assert.Equal(PaymentConfirmationStatus.Queued, result.Status);
        Assert.Equal(SubscriptionStatus.Upcoming, pending.Status);
        Assert.Null(pending.StartDate);
        Assert.Null(pending.EndDate);
    }

    [Fact]
    public async Task QueuedPackStartsWhenThePreviousOneHasNoCreditsLeft()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var current = await AddActiveAsync(db, client, plan, sessionsUsed: 9);
        var pending = await AddPendingAsync(db, client, plan);
        await new SubscriptionService(db).ConfirmPaymentAsync(pending.Id);

        current.SessionsUsed = 10;
        await db.SaveChangesAsync();
        var promoted = await SubscriptionQueue.PromoteNextAsync(
            db, client.Id, ActivityType.Aquabike, Today, CancellationToken.None);

        Assert.Same(pending, promoted);
        Assert.Equal(SubscriptionStatus.Active, pending.Status);
        Assert.Equal(Today, pending.StartDate);
    }

    [Fact]
    public async Task QueuedPackStartsWhenThePreviousOneIsPastItsEndDate()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var current = await AddActiveAsync(db, client, plan, sessionsUsed: 2);
        var queued = await AddPendingAsync(db, client, plan);
        await new SubscriptionService(db).ConfirmPaymentAsync(queued.Id);

        current.EndDate = Today.AddDays(-1);
        await db.SaveChangesAsync();
        var subscriptions = await new SubscriptionService(db).GetCurrentAsync(client.Id);

        Assert.Equal(SubscriptionStatus.Active, queued.Status);
        Assert.Contains(subscriptions, s => s.Id == queued.Id && s.Status == SubscriptionStatus.Active);
    }

    [Fact]
    public async Task OlderQueuedPackIsActivatedBeforeANewerOne()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var current = await AddActiveAsync(db, client, plan, sessionsUsed: 0);
        var older = await AddPendingAsync(db, client, plan);
        var service = new SubscriptionService(db);
        await service.ConfirmPaymentAsync(older.Id);

        current.SessionsUsed = 10;
        await db.SaveChangesAsync();
        var newer = await AddPendingAsync(db, client, plan);
        var result = await service.ConfirmPaymentAsync(newer.Id);

        Assert.Equal(SubscriptionStatus.Active, older.Status);
        Assert.Equal(PaymentConfirmationStatus.Queued, result.Status);
        Assert.Equal(SubscriptionStatus.Upcoming, newer.Status);
    }

    [Fact]
    public async Task OneOffSessionIsActivatedOnItsChosenDateEvenWithAnActivePack()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var pack = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        await AddActiveAsync(db, client, pack, sessionsUsed: 0);
        var chosenDate = Today.AddDays(3);
        var pending = await AddPendingAsync(db, client, oneOff, chosenDate);

        var result = await new SubscriptionService(db).ConfirmPaymentAsync(pending.Id);

        Assert.Equal(PaymentConfirmationStatus.Activated, result.Status);
        Assert.Equal(chosenDate, pending.StartDate);
        Assert.Equal(chosenDate, pending.EndDate);
    }

    [Fact]
    public async Task ConfirmingTwiceChangesNothingTheSecondTime()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pending = await AddPendingAsync(db, client, plan);
        var service = new SubscriptionService(db);
        await service.ConfirmPaymentAsync(pending.Id);

        var second = await service.ConfirmPaymentAsync(pending.Id);

        Assert.Equal(PaymentConfirmationStatus.NotPending, second.Status);
        Assert.Equal(SubscriptionStatus.Active, pending.Status);
        Assert.Equal(Today, pending.StartDate);
    }

    [Fact]
    public async Task UnpaidPurchaseIsNotListedInCurrentSubscriptions()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        await AddPendingAsync(db, client, plan);

        var subscriptions = await new SubscriptionService(db).GetCurrentAsync(client.Id);

        Assert.Empty(subscriptions);
    }

    [Fact]
    public async Task OverviewIncludesPendingPaymentSubscriptionsButCurrentSubscriptionsDoNot()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var otherClient = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pending = await AddPendingAsync(db, client, plan);
        await AddPendingAsync(db, otherClient, plan);
        var service = new SubscriptionService(db);

        var current = await service.GetCurrentAsync(client.Id);
        var overview = await service.GetOverviewAsync(client.Id);

        Assert.Empty(current);
        Assert.Collection(overview, subscription =>
        {
            Assert.Equal(pending.Id, subscription.Id);
            Assert.Equal(SubscriptionStatus.PendingPayment, subscription.Status);
        });
    }

    [Fact]
    public async Task OverviewIncludesPendingPaymentSubscriptionsButCurrentSubscriptionsDoNot()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var otherClient = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pending = await AddPendingAsync(db, client, plan);
        await AddPendingAsync(db, otherClient, plan);
        var service = new SubscriptionService(db);

        var current = await service.GetCurrentAsync(client.Id);
        var overview = await service.GetOverviewAsync(client.Id);

        Assert.Empty(current);
        Assert.Collection(overview, subscription =>
        {
            Assert.Equal(pending.Id, subscription.Id);
            Assert.Equal(SubscriptionStatus.PendingPayment, subscription.Status);
        });
    }

    [Fact]
    public async Task CurrentSubscriptionsCarryThePlanValidityDuration()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var pack = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var activePack = await AddActiveAsync(db, client, pack, sessionsUsed: 0);
        var session = await AddActiveAsync(db, client, oneOff, sessionsUsed: 0);

        var subscriptions = await new SubscriptionService(db).GetCurrentAsync(client.Id);

        Assert.Equal(5, subscriptions.Single(s => s.Id == activePack.Id).ValidityDuration);
        Assert.Equal(0, subscriptions.Single(s => s.Id == session.Id).ValidityDuration);
    
    [Fact]
    public async Task ExtendingActivePackUpdatesEndDateNotifiesClientAndLeavesQueueWaiting()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var active = await AddActiveAsync(db, client, plan, sessionsUsed: 3);
        var queued = new Subscription
        {
            Client = client,
            Plan = plan,
            PricePaid = plan.Price,
            Status = SubscriptionStatus.Upcoming,
            PaymentMethod = PaymentMethod.Online,
            PurchasedAt = DateTime.UtcNow
        };
        db.Subscriptions.Add(queued);
        await db.SaveChangesAsync();

        var newEndDate = Today.AddDays(40);
        var result = await new SubscriptionService(db).ExtendAsync(
            client.Id, active.Id, new ExtendSubscriptionRequest(newEndDate, "  maladie  "));

        Assert.Equal(ExtendSubscriptionStatus.Extended, result.Status);
        Assert.Equal(newEndDate, active.EndDate);
        Assert.Equal(SubscriptionStatus.Upcoming, queued.Status);
        Assert.Null(queued.StartDate);
        Assert.Null(queued.EndDate);
        var notification = Assert.Single(db.Notifications);
        Assert.Equal(client.Id, notification.RecipientId);
        Assert.Contains("Motif : maladie", notification.Message);
        Assert.Contains(newEndDate.ToString("dd/MM/yyyy"), notification.Message);
    }

    [Fact]
    public async Task ExtensionRejectsNonLaterDateAndEmptyReasonWithoutSaving()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var active = await AddActiveAsync(db, client, plan, sessionsUsed: 3);
        var service = new SubscriptionService(db);

        var invalidDate = await service.ExtendAsync(
            client.Id,
            active.Id,
            new ExtendSubscriptionRequest(active.EndDate!.Value, "motif"));
        var invalidReason = await service.ExtendAsync(
            client.Id,
            active.Id,
            new ExtendSubscriptionRequest(Today.AddDays(40), "  "));
        var oversizedReason = await service.ExtendAsync(
            client.Id,
            active.Id,
            new ExtendSubscriptionRequest(Today.AddDays(40), new string('x', 401)));

        Assert.Equal(ExtendSubscriptionStatus.InvalidEndDate, invalidDate.Status);
        Assert.Equal(ExtendSubscriptionStatus.InvalidReason, invalidReason.Status);
        Assert.Equal(ExtendSubscriptionStatus.InvalidReason, oversizedReason.Status);
        Assert.Equal(Today.AddDays(28), active.EndDate);
        Assert.Empty(db.Notifications);
    }

    [Fact]
    public async Task ExtensionRejectsOneOffAndExhaustedSubscriptions()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOffPlan = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var oneOff = new Subscription
        {
            Client = client,
            Plan = oneOffPlan,
            PricePaid = oneOffPlan.Price,
            StartDate = Today,
            EndDate = Today,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        var packPlan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var exhausted = await AddActiveAsync(db, client, packPlan, sessionsUsed: 10);
        db.Subscriptions.Add(oneOff);
        await db.SaveChangesAsync();

        var service = new SubscriptionService(db);
        var oneOffResult = await service.ExtendAsync(
            client.Id, oneOff.Id, new ExtendSubscriptionRequest(Today.AddDays(1), "motif"));
        var exhaustedResult = await service.ExtendAsync(
            client.Id, exhausted.Id, new ExtendSubscriptionRequest(Today.AddDays(40), "motif"));

        Assert.Equal(ExtendSubscriptionStatus.NotExtendable, oneOffResult.Status);
        Assert.Equal(ExtendSubscriptionStatus.NotExtendable, exhaustedResult.Status);
        Assert.Empty(db.Notifications);
    }

    private static AppDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings =>
                warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<User> AddClientAsync(AppDbContext db)
    {
        var client = new User
        {
            Role = Role.Client,
            FirstName = "Camille",
            LastName = "Dupont",
            Email = "camille@example.com"
        };
        db.Users.Add(client);
        await db.SaveChangesAsync();
        return client;
    }

    private static async Task<SubscriptionPlan> AddPlanAsync(AppDbContext db, int sessionCount, int weeks)
    {
        var plan = new SubscriptionPlan
        {
            ActivityType = ActivityType.Aquabike,
            Name = $"{sessionCount} séances - {weeks} semaines",
            Price = 10 * sessionCount,
            SessionCount = sessionCount,
            ValidityDuration = weeks,
            DurationUnit = DurationUnit.Week
        };
        db.SubscriptionPlans.Add(plan);
        await db.SaveChangesAsync();
        return plan;
    }

    private static async Task<Subscription> AddActiveAsync(
        AppDbContext db, User client, SubscriptionPlan plan, int sessionsUsed)
    {
        var subscription = new Subscription
        {
            Client = client,
            Plan = plan,
            PricePaid = plan.Price,
            StartDate = Today.AddDays(-7),
            EndDate = Today.AddDays(28),
            SessionsUsed = sessionsUsed,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online,
            PurchasedAt = DateTime.UtcNow.AddDays(-7)
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return subscription;
    }

    // Mirrors what the purchase endpoint will create: a one-off session already carries its chosen date.
    private static async Task<Subscription> AddPendingAsync(
        AppDbContext db, User client, SubscriptionPlan plan, DateOnly? sessionDate = null)
    {
        var subscription = new Subscription
        {
            Client = client,
            Plan = plan,
            PricePaid = plan.Price,
            StartDate = sessionDate,
            EndDate = sessionDate,
            Status = SubscriptionStatus.PendingPayment,
            PaymentMethod = PaymentMethod.Online,
            PurchasedAt = DateTime.UtcNow
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return subscription;
    }
}