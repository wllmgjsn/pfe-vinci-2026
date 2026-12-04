using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class SubscriptionPurchaseServiceTests
{
    private static readonly DateOnly Today = SessionGenerator.TodayInBrussels();

    [Fact]
    public async Task PreviewWithoutCurrentPackStartsToday()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);

        var result = await CreateService(db).PreviewAsync(client.Id, new(plan.Id, null));

        Assert.Equal(PurchaseStatus.Ok, result.Status);
        Assert.False(result.Summary!.IsQueued);
        Assert.Equal(Today, result.Summary.StartDate);
        Assert.Equal(Today.AddDays(35), result.Summary.EndDate);
    }

    [Fact]
    public async Task PreviewWithCurrentPackStartsAfterIt()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var current = await AddActiveAsync(db, client, plan);

        var result = await CreateService(db).PreviewAsync(client.Id, new(plan.Id, null));

        Assert.True(result.Summary!.IsQueued);
        Assert.Equal(current.EndDate!.Value.AddDays(1), result.Summary.StartDate);
    }

    [Fact]
    public async Task InactivePlanCannotBeBought()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5, isActive: false);

        var result = await CreateService(db).CreateAsync(client.Id, new(plan.Id, null));

        Assert.Equal(PurchaseStatus.PlanNotFound, result.Status);
        Assert.Empty(db.Subscriptions);
    }

    [Fact]
    public async Task OneOffSessionNeedsADate()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);

        var result = await CreateService(db).CreateAsync(client.Id, new(oneOff.Id, null));

        Assert.Equal(PurchaseStatus.SessionDateRequired, result.Status);
    }

    [Fact]
    public async Task OneOffSessionNeedsASessionOnThatDate()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        await AddSessionAsync(db, DateTime.UtcNow.AddDays(3));

        var result = await CreateService(db).CreateAsync(client.Id, new(oneOff.Id, Today.AddDays(10)));

        Assert.Equal(PurchaseStatus.NoSessionOnDate, result.Status);
    }

    [Fact]
    public async Task OneOffSessionIsCreatedForItsDate()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var startsAt = DateTime.UtcNow.AddDays(3);
        await AddSessionAsync(db, startsAt);
        var sessionDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
            startsAt, TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels")));

        var result = await CreateService(db).CreateAsync(client.Id, new(oneOff.Id, sessionDate));

        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Equal(PurchaseStatus.Ok, result.Status);
        Assert.Equal(sessionDate, subscription.StartDate);
        Assert.Equal(sessionDate, subscription.EndDate);
    }

    [Fact]
    public async Task PurchaseWaitsForPaymentAtThePlanPrice()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);

        var result = await CreateService(db).CreateAsync(client.Id, new(plan.Id, null));

        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Equal(subscription.Id, result.Summary!.SubscriptionId);
        Assert.Equal(SubscriptionStatus.PendingPayment, subscription.Status);
        Assert.Equal(PaymentMethod.Online, subscription.PaymentMethod);
        Assert.Equal(plan.Price, subscription.PricePaid);
    }

    [Fact]
    public async Task PaymentActivatesThePurchase()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var service = CreateService(db);
        var created = await service.CreateAsync(client.Id, new(plan.Id, null));

        var result = await service.SimulatePaymentAsync(client.Id, created.Summary!.SubscriptionId!.Value);

        Assert.Equal(PendingPurchaseStatus.Ok, result.Status);
        Assert.Equal(nameof(SubscriptionStatus.Active), result.Payment!.Status);
        Assert.Equal(Today, result.Payment.StartDate);
    }

    [Fact]
    public async Task ClientCannotPaySomeoneElsesPurchase()
    {
        await using var db = CreateDatabase();
        var owner = await AddClientAsync(db);
        var other = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var service = CreateService(db);
        var created = await service.CreateAsync(owner.Id, new(plan.Id, null));

        var result = await service.SimulatePaymentAsync(other.Id, created.Summary!.SubscriptionId!.Value);

        Assert.Equal(PendingPurchaseStatus.NotFound, result.Status);
        Assert.Equal(SubscriptionStatus.PendingPayment, (await db.Subscriptions.SingleAsync()).Status);
    }

    [Fact]
    public async Task UnpaidPurchaseCanBeCancelled()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var service = CreateService(db);
        var created = await service.CreateAsync(client.Id, new(plan.Id, null));

        var result = await service.CancelAsync(client.Id, created.Summary!.SubscriptionId!.Value);

        Assert.Equal(PendingPurchaseStatus.Ok, result.Status);
        Assert.Empty(db.Subscriptions);
    }

    [Fact]
    public async Task PaidPurchaseCannotBeCancelled()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var service = CreateService(db);
        var created = await service.CreateAsync(client.Id, new(plan.Id, null));
        var subscriptionId = created.Summary!.SubscriptionId!.Value;
        await service.SimulatePaymentAsync(client.Id, subscriptionId);

        var result = await service.CancelAsync(client.Id, subscriptionId);

        Assert.Equal(PendingPurchaseStatus.NotPending, result.Status);
        Assert.Single(db.Subscriptions);
    }

    private static SubscriptionPurchaseService CreateService(AppDbContext db) =>
        new(db, new SubscriptionService(db));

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
            Email = $"{Guid.NewGuid()}@example.com"
        };
        db.Users.Add(client);
        await db.SaveChangesAsync();
        return client;
    }

    private static async Task<SubscriptionPlan> AddPlanAsync(
        AppDbContext db, int sessionCount, int weeks, bool isActive = true)
    {
        var plan = new SubscriptionPlan
        {
            ActivityType = ActivityType.Aquabike,
            Name = $"{sessionCount} séances - {weeks} semaines",
            Price = 10 * sessionCount,
            SessionCount = sessionCount,
            ValidityDuration = weeks,
            DurationUnit = DurationUnit.Week,
            IsActive = isActive
        };
        db.SubscriptionPlans.Add(plan);
        await db.SaveChangesAsync();
        return plan;
    }

    private static async Task<Subscription> AddActiveAsync(AppDbContext db, User client, SubscriptionPlan plan)
    {
        var subscription = new Subscription
        {
            Client = client,
            Plan = plan,
            PricePaid = plan.Price,
            StartDate = Today.AddDays(-7),
            EndDate = Today.AddDays(28),
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online,
            PurchasedAt = DateTime.UtcNow.AddDays(-7)
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return subscription;
    }

    private static async Task AddSessionAsync(AppDbContext db, DateTime startsAtUtc)
    {
        db.Sessions.Add(new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = startsAtUtc,
            Status = SessionStatus.Scheduled
        });
        await db.SaveChangesAsync();
    }
}