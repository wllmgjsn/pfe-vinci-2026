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
    public async Task AdminCanShortenPackThenRemoveItWithoutDeletingItsHistory()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pack = await AddActiveAsync(db, client, plan, sessionsUsed: 1);
        var reservation = new Reservation
        {
            Client = client,
            Subscription = pack,
            Session = new Session { ActivityType = plan.ActivityType, StartsAt = DateTime.UtcNow.AddDays(-1) },
            Status = ReservationStatus.Present
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();

        var service = new SubscriptionService(db);
        var update = new UpdateSubscriptionRequest(2, Today.AddDays(-3), Today, null);
        var wrongClient = await service.ManageAsync(client.Id + 1, pack.Id, update.Reason, update, default);
        Assert.Equal(ManageSubscriptionStatus.NotFound, wrongClient.Status);

        var edit = await service.ManageAsync(client.Id, pack.Id, update.Reason, update, default);
        Assert.Equal(ManageSubscriptionStatus.Saved, edit.Status);
        Assert.Equal(Today, pack.EndDate);
        Assert.Equal(Today.AddDays(-3), pack.StartDate);
        Assert.Equal(2, pack.SessionsUsed);

        var removal = await service.ManageAsync(client.Id, pack.Id, null, null, default);
        Assert.Equal(ManageSubscriptionStatus.Saved, removal.Status);
        Assert.Empty(await service.GetCurrentAsync(client.Id));
        Assert.Empty(await SubscriptionPeriod.LoadCandidatesAsync(db, client.Id, Today, default));
        Assert.Equal(ReservationStatus.Present, (await db.Reservations.SingleAsync()).Status);
        Assert.Equal(SubscriptionStatus.Removed, (await db.Subscriptions.SingleAsync()).Status);
        Assert.Equal(2, await db.Notifications.CountAsync());
        Assert.All(await db.Notifications.ToListAsync(),
            notification => Assert.DoesNotContain("Motif", notification.Message));
    }

    [Fact]
    public async Task AdminCannotInvalidateUpcomingReservationsByEditingOrRemovingTheirPack()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pack = await AddActiveAsync(db, client, plan, sessionsUsed: 1);
        var originalEnd = pack.EndDate;
        db.Reservations.Add(new Reservation
        {
            Client = client,
            Subscription = pack,
            Session = new Session { ActivityType = plan.ActivityType, StartsAt = DateTime.UtcNow.AddDays(3) },
            Status = ReservationStatus.Confirmed
        });
        await db.SaveChangesAsync();

        var service = new SubscriptionService(db);
        var edit = await service.ManageAsync(client.Id, pack.Id, "Correction",
            new UpdateSubscriptionRequest(1, pack.StartDate, Today, "Correction"), default);
        var lowerUsage = await service.ManageAsync(client.Id, pack.Id, "Correction",
            new UpdateSubscriptionRequest(0, pack.StartDate, pack.EndDate, "Correction"), default);
        Assert.Equal(ManageSubscriptionStatus.Conflict, lowerUsage.Status);
        var removal = await service.ManageAsync(client.Id, pack.Id, "Doublon", null, default);

        Assert.Equal(ManageSubscriptionStatus.Conflict, edit.Status);
        Assert.Equal(ManageSubscriptionStatus.Conflict, removal.Status);
        Assert.Equal(originalEnd, pack.EndDate);
        Assert.Equal(SubscriptionStatus.Active, pack.Status);
        Assert.Empty(db.Notifications);
    }

    [Fact]
    public async Task AdminCanEditMixedActivityUsageWithoutBreakingCreditsOrReservations()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        plan.SecondaryActivityType = ActivityType.Aquapower;
        plan.SecondarySessionCount = 5;
        var pack = await AddActiveAsync(db, client, plan, sessionsUsed: 4);
        pack.SecondarySessionsUsed = 2;
        var reservedSession = new Session
        {
            ActivityType = ActivityType.Aquapower,
            StartsAt = Today.AddDays(5).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc)
        };
        db.Reservations.Add(new Reservation
        {
            Client = client,
            Subscription = pack,
            Session = reservedSession,
            Status = ReservationStatus.Confirmed
        });
        await db.SaveChangesAsync();

        var service = new SubscriptionService(db);
        var invalidTotal = await service.ManageAsync(
            client.Id, pack.Id, "Correction",
            new UpdateSubscriptionRequest(1, pack.StartDate, pack.EndDate, "Correction"), default);
        var invalidSecondary = await service.ManageAsync(
            client.Id, pack.Id, "Correction",
            new UpdateSubscriptionRequest(5, pack.StartDate, pack.EndDate, "Correction", 0), default);

        Assert.Equal(ManageSubscriptionStatus.Invalid, invalidTotal.Status);
        Assert.Equal(ManageSubscriptionStatus.Conflict, invalidSecondary.Status);
        Assert.Equal(4, pack.SessionsUsed);
        Assert.Equal(2, pack.SecondarySessionsUsed);

        var updated = await service.ManageAsync(
            client.Id, pack.Id, "Correction",
            new UpdateSubscriptionRequest(6, pack.StartDate, pack.EndDate, "Correction", 3), default);
        var listed = Assert.Single(await service.GetCurrentAsync(client.Id));

        Assert.Equal(ManageSubscriptionStatus.Saved, updated.Status);
        Assert.Equal(6, pack.SessionsUsed);
        Assert.Equal(3, pack.SecondarySessionsUsed);
        Assert.Equal(
            [
                new SubscriptionActivityBalance(ActivityType.Aquabike, 5, 2),
                new SubscriptionActivityBalance(ActivityType.Aquapower, 5, 2)
            ],
            listed.ActivityBalances);
    }

    [Fact]
    public async Task ManualFuturePeriodDoesNotMoveForAnEarlierReservation()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pack = await AddPendingAsync(db, client, plan);
        var service = new SubscriptionService(db);
        await service.ConfirmPaymentAsync(pack.Id);

        var edit = await service.ManageAsync(client.Id, pack.Id, "Correction",
            new UpdateSubscriptionRequest(0, Today.AddDays(10), Today.AddDays(20), "Correction"), default);

        Assert.Equal(ManageSubscriptionStatus.Saved, edit.Status);
        Assert.True(pack.HasCustomPeriod);
        Assert.Equal(SubscriptionStatus.Inactive, pack.Status);
        var candidate = Assert.Single(await SubscriptionPeriod.LoadCandidatesAsync(db, client.Id, Today, default));
        var closures = await ClosureCalendar.LoadAsync(db, default);
        Assert.Null(SubscriptionPeriod.Fit(
            candidate, ActivityType.Aquabike, Today.AddDays(9), Today, closures));
        Assert.NotNull(SubscriptionPeriod.Fit(
            candidate, ActivityType.Aquabike, Today.AddDays(10), Today, closures));
    }

    [Fact]
    public async Task PaidPackStaysInactiveWithoutDates()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        var plan = await AddPlanAsync(db, sessionCount: 10, weeks: 5);
        var pending = await AddPendingAsync(db, client, plan);

        var result = await new SubscriptionService(db).ConfirmPaymentAsync(pending.Id);
        var listed = Assert.Single(await new SubscriptionService(db).GetCurrentAsync(client.Id));

        Assert.Equal(PaymentConfirmationStatus.AwaitingBooking, result.Status);
        Assert.Equal(SubscriptionStatus.Inactive, listed.Status);
        Assert.Null(listed.StartDate);
        Assert.Null(listed.EndDate);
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
        Assert.Equal(SubscriptionStatus.Inactive, pending.Status);
        Assert.Null(pending.StartDate);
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
    }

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
            Status = SubscriptionStatus.Inactive,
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
        Assert.Equal(SubscriptionStatus.Inactive, queued.Status);
        Assert.Null(queued.StartDate);
        Assert.Null(queued.EndDate);
        var notification = Assert.Single(db.Notifications);
        Assert.Equal(client.Id, notification.RecipientId);
        Assert.Contains("Motif : maladie", notification.Message);
        Assert.Contains(newEndDate.ToString("dd'/'MM'/'yyyy"), notification.Message);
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