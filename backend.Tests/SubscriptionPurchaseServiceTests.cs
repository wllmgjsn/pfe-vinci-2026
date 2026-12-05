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

        var result = await CreateService(db).PreviewAsync(client.Id, new(plan.Id));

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

        var result = await CreateService(db).PreviewAsync(client.Id, new(plan.Id));

        Assert.True(result.Summary!.IsQueued);
        Assert.Equal(current.EndDate!.Value.AddDays(1), result.Summary.StartDate);
    }

    [Fact]
    public async Task InactivePlanCannotBeBought()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5, isActive: false);

        var result = await CreateService(db).CreateAsync(client.Id, new(plan.Id));

        Assert.Equal(PurchaseStatus.PlanNotFound, result.Status);
        Assert.Empty(db.Subscriptions);
    }

    [Fact]
    public async Task OneOffSessionIsNotSoldAsASubscription()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);

        var result = await CreateService(db).CreateAsync(client.Id, new(oneOff.Id));

        Assert.Equal(PurchaseStatus.PlanNotFound, result.Status);
        Assert.Empty(db.Subscriptions);
    }

    [Fact]
    public async Task PurchaseWaitsForPaymentAtThePlanPrice()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);

        var result = await CreateService(db).CreateAsync(client.Id, new(plan.Id));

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
        var created = await service.CreateAsync(client.Id, new(plan.Id));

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
        var created = await service.CreateAsync(owner.Id, new(plan.Id));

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
        var created = await service.CreateAsync(client.Id, new(plan.Id));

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
        var created = await service.CreateAsync(client.Id, new(plan.Id));
        var subscriptionId = created.Summary!.SubscriptionId!.Value;
        await service.SimulatePaymentAsync(client.Id, subscriptionId);

        var result = await service.CancelAsync(client.Id, subscriptionId);

        Assert.Equal(PendingPurchaseStatus.NotPending, result.Status);
        Assert.Single(db.Subscriptions);
    }

    [Fact]
    public async Task CashSaleSavesEveryPlanAndQueuesTheSecondPack()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);

        var result = await CreateService(db).SellForCashAsync(client.Id, new([plan.Id, plan.Id, oneOff.Id], PaymentMethod.Cash));

        Assert.Equal(CashSaleStatus.Ok, result);
        var saved = await db.Subscriptions.OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(3, saved.Count);
        Assert.All(saved, s => Assert.Equal(PaymentMethod.Cash, s.PaymentMethod));
        Assert.Equal(SubscriptionStatus.Active, saved[0].Status);
        Assert.Equal(SubscriptionStatus.Upcoming, saved[1].Status);
        Assert.Equal(SubscriptionStatus.Active, saved[2].Status);
        Assert.Equal(Today, saved[2].StartDate);
        Assert.Equal(Today, saved[2].EndDate);
    }

    [Fact]
    public async Task CashSaleWithAnInactivePlanSavesNothing()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var inactive = await AddPlanAsync(db, sessionCount: 20, weeks: 10, isActive: false);

        var result = await CreateService(db).SellForCashAsync(client.Id, new([plan.Id, inactive.Id], PaymentMethod.Cash));

        Assert.Equal(CashSaleStatus.InvalidPlans, result);
        Assert.Empty(db.Subscriptions);
    }

    [Theory]
    [InlineData(PaymentMethod.Card, CashSaleStatus.Ok, 1)]
    [InlineData(PaymentMethod.Online, CashSaleStatus.InvalidPaymentMethod, 0)]
    [InlineData(null, CashSaleStatus.InvalidPaymentMethod, 0)]
    public async Task CounterSaleOnlyAcceptsCashOrCard(PaymentMethod? method, CashSaleStatus expected, int count)
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);

        var result = await CreateService(db).SellForCashAsync(client.Id, new([plan.Id], method));

        Assert.Equal(expected, result);
        Assert.Equal(count, await db.Subscriptions.CountAsync(s => s.PaymentMethod == method));
        Assert.Equal(count, await db.Subscriptions.CountAsync());
    }

    [Fact]
    public async Task CounterSaleSetsTheChosenDateOnEachOneOffSession()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        DateOnly[] dates = [Today.AddDays(3), Today.AddDays(10)];

        var result = await CreateService(db).SellForCashAsync(
            client.Id, new([oneOff.Id, oneOff.Id], PaymentMethod.Cash, dates));

        Assert.Equal(CashSaleStatus.Ok, result);
        var saved = await db.Subscriptions.OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(dates, saved.Select(s => s.StartDate!.Value));
        Assert.Equal(dates, saved.Select(s => s.EndDate!.Value));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1, 2)]
    public async Task CounterSaleWithWrongDatesSavesNothing(params int[] offsets)
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var dates = offsets.Select(offset => Today.AddDays(offset)).ToList();

        var result = await CreateService(db).SellForCashAsync(
            client.Id, new([oneOff.Id], PaymentMethod.Cash, dates));

        Assert.Equal(CashSaleStatus.InvalidDates, result);
        Assert.Empty(db.Subscriptions);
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
}