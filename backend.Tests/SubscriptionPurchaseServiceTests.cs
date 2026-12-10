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
    public async Task PreviewGivesTheValidityWithoutDates()
    {
        await using var db = CreateDatabase();
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);

        var result = await CreateService(db).PreviewAsync(new(plan.Id));

        Assert.Equal(PurchaseStatus.Ok, result.Status);
        Assert.Equal(5, result.Summary!.ValidityDuration);
        Assert.Equal(nameof(DurationUnit.Week), result.Summary.DurationUnit);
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
    public async Task AnonymizedClientCannotViewExtendOrBuySubscriptions()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var existing = await AddActiveAsync(db, client, plan);
        client.FirstName = "Client";
        client.LastName = "Anonymisé";
        client.Email = null;
        client.IsActive = false;
        client.IsAnonymized = true;
        await db.SaveChangesAsync();
        var purchases = CreateService(db);
        var subscriptions = new SubscriptionService(db);

        var listed = await subscriptions.GetCurrentAsync(client.Id);
        var extension = await subscriptions.ExtendAsync(
            client.Id, existing.Id,
            new ExtendSubscriptionRequest(Today.AddDays(40), "Correction"));
        var purchase = await purchases.CreateAsync(client.Id, new(plan.Id));

        Assert.Empty(listed);
        Assert.Equal(ExtendSubscriptionStatus.NotFound, extension.Status);
        Assert.Equal(PurchaseStatus.ClientNotFound, purchase.Status);
        Assert.Single(await db.Subscriptions.ToListAsync());
        Assert.Equal(SubscriptionStatus.Active, existing.Status);
        Assert.Equal(0, existing.SessionsUsed);
        Assert.Equal(Today.AddDays(28), existing.EndDate);
    }

    [Theory]
    [InlineData(ActivityType.Aquabike)]
    [InlineData(ActivityType.Aquapower)]
    [InlineData(ActivityType.Aquagym)]
    public async Task PurchaseSupportsEveryActivity(ActivityType activity)
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5, activity: activity);

        var result = await CreateService(db).CreateAsync(client.Id, new(plan.Id));

        Assert.Equal(PurchaseStatus.Ok, result.Status);
        Assert.Equal(plan.Id, result.Summary!.PlanId);
        Assert.Equal(SubscriptionStatus.PendingPayment, (await db.Subscriptions.SingleAsync()).Status);
    }

    [Fact]
    public async Task PaymentLeavesThePackInactive()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var service = CreateService(db);
        var created = await service.CreateAsync(client.Id, new(plan.Id));

        var result = await service.SimulatePaymentAsync(client.Id, created.Summary!.SubscriptionId!.Value);

        Assert.Equal(PendingPurchaseStatus.Ok, result.Status);
        Assert.Equal(nameof(SubscriptionStatus.Inactive), result.Payment!.Status);
        Assert.Null(result.Payment.StartDate);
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
    public async Task CashSaleSavesEveryPlanAndLeavesThePacksInactive()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        client.Email = null;
        client.PhoneNumber = "0470123456";
        db.Users.Add(new User { Role = Role.Student, FirstName = "Sam", LastName = "Étudiant" });
        await db.SaveChangesAsync();
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var session = await AddSessionAsync(db, daysAhead: 1);

        var result = await CreateService(db).SellForCashAsync(
            client.Id, new([plan.Id, plan.Id, oneOff.Id], PaymentMethod.Cash, [session.Id]));

        Assert.Equal(CashSaleStatus.Ok, result);
        var saved = await db.Subscriptions.OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(3, saved.Count);
        Assert.All(saved, s => Assert.Equal(PaymentMethod.Cash, s.PaymentMethod));
        Assert.Equal(SubscriptionStatus.Inactive, saved[0].Status);
        Assert.Equal(SubscriptionStatus.Inactive, saved[1].Status);
        Assert.Null(saved[0].StartDate);
        Assert.Equal(SubscriptionStatus.Active, saved[2].Status);
        Assert.Equal(Today.AddDays(1), saved[2].StartDate);
        Assert.Equal(Today.AddDays(1), saved[2].EndDate);
        var notification = Assert.Single(db.Notifications);
        Assert.Equal(client.Id, notification.RecipientId);
        Assert.Contains("achat au comptoir", notification.Message);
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
    public async Task CounterSaleBooksEachOneOffSessionWithItsOwnSubscription()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var pack = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var current = await AddActiveAsync(db, client, pack);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var first = await AddSessionAsync(db, daysAhead: 3);
        var second = await AddSessionAsync(db, daysAhead: 10);

        var result = await CreateService(db).SellForCashAsync(
            client.Id, new([oneOff.Id, oneOff.Id], PaymentMethod.Cash, [first.Id, second.Id]));

        Assert.Equal(CashSaleStatus.Ok, result);
        var sold = await db.Subscriptions.Where(s => s.PlanId == oneOff.Id).OrderBy(s => s.Id).ToListAsync();
        DateOnly[] dates = [Today.AddDays(3), Today.AddDays(10)];
        Assert.Equal(dates, sold.Select(s => s.StartDate!.Value));
        Assert.Equal(dates, sold.Select(s => s.EndDate!.Value));
        Assert.All(sold, s => Assert.Equal(1, s.SessionsUsed));
        var reservations = await db.Reservations.OrderBy(r => r.SubscriptionId).ToListAsync();
        Assert.Equal([first.Id, second.Id], reservations.Select(r => r.SessionId));
        Assert.Equal(sold.Select(s => s.Id), reservations.Select(r => r.SubscriptionId));
        Assert.Equal(0, current.SessionsUsed);

        // Booked, it has no credit left but is still listed.
        var listed = await new SubscriptionService(db).GetCurrentAsync(client.Id);
        Assert.Equal(
            [first.StartsAt, second.StartsAt],
            listed.Where(s => s.ValidityDuration == 0).Select(s => s.SessionStartsAt!.Value));
        Assert.Null(listed.Single(s => s.Id == current.Id).SessionStartsAt);
    }

    [Fact]
    public async Task CounterSaleForAFullSessionSavesNothing()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var other = await AddClientAsync(db);
        var pack = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var session = await AddSessionAsync(db, daysAhead: 1, maxParticipants: 1);
        db.Reservations.Add(new Reservation { ClientId = other.Id, SessionId = session.Id });
        await db.SaveChangesAsync();

        var result = await CreateService(db).SellForCashAsync(
            client.Id, new([pack.Id, oneOff.Id], PaymentMethod.Cash, [session.Id]));

        Assert.Equal(CashSaleStatus.SessionFull, result);
        Assert.Empty(db.Subscriptions);
    }

    [Theory]
    [InlineData(-1, ActivityType.Aquabike)]
    [InlineData(1, ActivityType.Aquagym)]
    public async Task CounterSaleRefusesAPastOrWrongActivitySession(int daysAhead, ActivityType activity)
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);
        var session = await AddSessionAsync(db, daysAhead, activity: activity);

        var result = await CreateService(db).SellForCashAsync(
            client.Id, new([oneOff.Id], PaymentMethod.Cash, [session.Id]));

        Assert.Equal(CashSaleStatus.InvalidSessions, result);
        Assert.Empty(db.Subscriptions);
    }

    [Fact]
    public async Task CounterSaleNeedsASessionForEachOneOff()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var oneOff = await AddPlanAsync(db, sessionCount: 1, weeks: 0);

        var result = await CreateService(db).SellForCashAsync(client.Id, new([oneOff.Id], PaymentMethod.Cash));

        Assert.Equal(CashSaleStatus.InvalidSessions, result);
        Assert.Empty(db.Subscriptions);
    }

    private static async Task<Session> AddSessionAsync(
        AppDbContext db, int daysAhead, int maxParticipants = 16, ActivityType activity = ActivityType.Aquabike)
    {
        var session = new Session
        {
            ActivityType = activity,
            // Noon UTC falls on the same day in Brussels.
            StartsAt = Today.AddDays(daysAhead).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
            MaxParticipants = maxParticipants
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    private static SubscriptionPurchaseService CreateService(AppDbContext db) =>
        new(db, new SubscriptionService(db), new SessionService(db));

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
        AppDbContext db,
        int sessionCount,
        int weeks,
        bool isActive = true,
        ActivityType activity = ActivityType.Aquabike)
    {
        var plan = new SubscriptionPlan
        {
            ActivityType = activity,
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
