using backend.Data;
using backend.Contracts.Subscriptions;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class BookingServiceTests
{
    private static readonly DateOnly Today = SessionGenerator.TodayInBrussels();

    [Fact]
    public async Task FirstBookingNeedsConfirmationThenStartsThePackOnTheSessionDay()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        var session = await AddSessionAsync(db, daysAhead: 10);

        var unconfirmed = await Book(db, pack, session);
        var confirmed = await Book(db, pack, session, pack.Id);

        Assert.Equal(BookingFailure.ConfirmationRequired, unconfirmed.Failure);
        Assert.Null(confirmed.Failure);
        Assert.Equal(Today.AddDays(10), pack.StartDate);
        Assert.Equal(Today.AddDays(45), pack.EndDate);
        Assert.Equal(SubscriptionStatus.Inactive, pack.Status);
        Assert.Equal(1, pack.SessionsUsed);
    }

    [Fact]
    public async Task AnonymizedClientCannotBookOrBeAddedToASession()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        var session = await AddSessionAsync(db, daysAhead: 10);
        var client = pack.Client;
        client.FirstName = "Client";
        client.LastName = "Anonymisé";
        client.Email = null;
        client.IsActive = false;
        client.IsAnonymized = true;
        await db.SaveChangesAsync();

        var selfServiceBooking = await Book(db, pack, session, pack.Id);
        var staffAddition = await new SessionService(db).AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);

        Assert.Equal(BookingFailure.ClientNotFound, selfServiceBooking.Failure);
        Assert.Equal(AddClientToSessionStatus.ClientNotFound, staffAddition.Status);
        Assert.Equal(0, pack.SessionsUsed);
        Assert.Empty(await db.Reservations.ToListAsync());
    }

    [Fact]
    public async Task EarlierSessionMovesThePackWhileEveryReservationStillFits()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        await Book(db, pack, await AddSessionAsync(db, daysAhead: 20), pack.Id);

        var result = await Book(db, pack, await AddSessionAsync(db, daysAhead: 3), pack.Id);

        Assert.Null(result.Failure);
        Assert.Equal(Today.AddDays(3), pack.StartDate);
        Assert.Equal(Today.AddDays(38), pack.EndDate);
    }

    [Fact]
    public async Task SessionTooFarFromTheReservationsIsRefused()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        await Book(db, pack, await AddSessionAsync(db, daysAhead: 40), pack.Id);

        var result = await Book(db, pack, await AddSessionAsync(db, daysAhead: 2), pack.Id);

        Assert.Equal(BookingFailure.SubscriptionUnavailable, result.Failure);
        Assert.Equal(Today.AddDays(40), pack.StartDate);
    }

    [Fact]
    public async Task SessionInsideThePeriodIsBookedWithoutConfirmation()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        await Book(db, pack, await AddSessionAsync(db, daysAhead: 5), pack.Id);

        var result = await Book(db, pack, await AddSessionAsync(db, daysAhead: 12));

        Assert.Null(result.Failure);
        Assert.Equal(2, pack.SessionsUsed);
    }

    [Fact]
    public async Task StartedPackDoesNotCoverASessionAfterItsEnd()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        await Book(db, pack, await AddSessionAsync(db, daysAhead: 1), pack.Id);
        pack.StartDate = Today.AddDays(-30);
        pack.EndDate = Today.AddDays(5);
        await db.SaveChangesAsync();
        var late = await AddSessionAsync(db, daysAhead: 12);

        var result = await Book(db, pack, late);

        Assert.Equal(BookingFailure.OutsideValidity, result.Failure);
    }

    [Fact]
    public async Task CancellingTheFirstReservationMovesTheStartThenClearsIt()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        var first = await AddSessionAsync(db, daysAhead: 5);
        var second = await AddSessionAsync(db, daysAhead: 12);
        await Book(db, pack, first, pack.Id);
        await Book(db, pack, second);
        var sessions = new SessionService(db);

        await sessions.CancelSessionAsync(first.Id, "Piscine fermée", default);
        var movedStart = pack.StartDate;
        await sessions.CancelSessionAsync(second.Id, "Piscine fermée", default);

        Assert.Equal(Today.AddDays(12), movedStart);
        Assert.Null(pack.StartDate);
        Assert.Null(pack.EndDate);
        Assert.Equal(0, pack.SessionsUsed);
        Assert.Equal(SubscriptionStatus.Inactive, pack.Status);
    }

    [Fact]
    public async Task ClosedDaysInThePeriodPushTheEndDate()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        // Two closed days inside the 5 weeks, and two more only reached thanks to that extension.
        db.Closures.AddRange(
            new Closure { StartDate = Today.AddDays(20), EndDate = Today.AddDays(21) },
            new Closure { StartDate = Today.AddDays(46), EndDate = Today.AddDays(47) });
        await db.SaveChangesAsync();

        await Book(db, pack, await AddSessionAsync(db, daysAhead: 10), pack.Id);

        Assert.Equal(Today.AddDays(49), pack.EndDate);
        Assert.Equal(4, pack.ClosureDays);
    }

    [Fact]
    public async Task ClosureAddedThenRemovedKeepsTheEndDateSetByAnAdmin()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        pack.StartDate = Today.AddDays(-7);
        pack.EndDate = Today.AddDays(30);
        await db.SaveChangesAsync();
        var closures = new ClosureService(db, new SessionService(db));

        var saved = await closures.CreateAsync(
            new(Today.AddDays(3), Today.AddDays(9), "Vidange"), default);
        var extendedEnd = pack.EndDate;
        await closures.DeleteAsync(saved.Closures![0].Id, default);

        Assert.Equal(Today.AddDays(37), extendedEnd);
        Assert.Equal(Today.AddDays(30), pack.EndDate);
        Assert.Equal(0, pack.ClosureDays);
    }

    [Fact]
    public async Task CancellingASessionAddsAWeekToAStartedPack()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        var session = await AddSessionAsync(db, daysAhead: 8);
        await Book(db, pack, session, pack.Id);
        pack.StartDate = Today.AddDays(-7);
        pack.EndDate = Today.AddDays(28);
        await db.SaveChangesAsync();

        await new SessionService(db).CancelSessionAsync(session.Id, "Coach malade", default);

        Assert.Equal(Today.AddDays(35), pack.EndDate);
        Assert.Equal(0, pack.SessionsUsed);
        var notification = Assert.Single(db.Notifications, n => n.RecipientId == pack.ClientId);
        Assert.Contains($"{Today.AddDays(35):dd'/'MM'/'yyyy}", notification.Message);
    }

    [Fact]
    public async Task CancellingASessionLeavesAPackThatHasNotStarted()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        var first = await AddSessionAsync(db, daysAhead: 5);
        var second = await AddSessionAsync(db, daysAhead: 12);
        await Book(db, pack, first, pack.Id);
        await Book(db, pack, second);

        await new SessionService(db).CancelSessionAsync(second.Id, "Coach malade", default);

        Assert.Equal(Today.AddDays(5), pack.StartDate);
        Assert.Equal(Today.AddDays(40), pack.EndDate);
    }

    [Fact]
    public async Task ClosedDaysInTheAddedWeekPushTheEndFurther()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        var session = await AddSessionAsync(db, daysAhead: 8);
        await Book(db, pack, session, pack.Id);
        pack.StartDate = Today.AddDays(-7);
        pack.EndDate = Today.AddDays(28);
        db.Closures.Add(new Closure { StartDate = Today.AddDays(30), EndDate = Today.AddDays(31) });
        await db.SaveChangesAsync();

        await new SessionService(db).CancelSessionAsync(session.Id, "Coach malade", default);

        Assert.Equal(Today.AddDays(37), pack.EndDate);
        Assert.Equal(2, pack.ClosureDays);
    }

    [Fact]
    public async Task ClosureCancellingASessionOnlyAddsTheClosedDays()
    {
        await using var db = CreateDatabase();
        var pack = await AddPackAsync(db);
        var session = await AddSessionAsync(db, daysAhead: 8);
        await Book(db, pack, session, pack.Id);
        pack.StartDate = Today.AddDays(-7);
        pack.EndDate = Today.AddDays(28);
        await db.SaveChangesAsync();

        await new ClosureService(db, new SessionService(db))
            .CreateAsync(new(Today.AddDays(8), Today.AddDays(8), "Vidange"), default);

        Assert.Equal(Today.AddDays(29), pack.EndDate);
    }

    [Fact]
    public async Task CancelledOneOffCanBeUsedForAnotherSession()
    {
        await using var db = CreateDatabase();
        var oneOff = await AddPackAsync(db);
        oneOff.Plan.SessionCount = 1;
        oneOff.Plan.ValidityDuration = 0;
        oneOff.Status = SubscriptionStatus.Active;
        // Its former day is past: the unused one-off stays usable.
        oneOff.StartDate = oneOff.EndDate = Today.AddDays(-3);
        await db.SaveChangesAsync();
        var session = await AddSessionAsync(db, daysAhead: 8);
        var sessions = new SessionService(db);

        var offered = Assert.Single(await sessions.GetSchedule(oneOff.ClientId));
        var listed = Assert.Single(await new SubscriptionService(db).GetCurrentAsync(oneOff.ClientId));
        var withoutAsking = await Book(db, oneOff, session);
        var booked = await Book(db, oneOff, session, oneOff.Id);

        Assert.Equal(oneOff.Id, offered.ReusableSingleSessionId);
        Assert.Equal(1, offered.ReusableSingleSessionCount);
        Assert.Null(listed.StartDate);
        Assert.Equal(BookingFailure.NoActiveSubscription, withoutAsking.Failure);
        Assert.Null(booked.Failure);
        Assert.Equal(Today.AddDays(8), oneOff.StartDate);
        Assert.Equal(Today.AddDays(8), oneOff.EndDate);
        Assert.Equal(1, oneOff.SessionsUsed);
    }

    [Fact]
    public async Task MixedPackKeepsTheTwoActivityBalancesIndependent()
    {
        await using var db = CreateDatabase();
        var pack = await AddMixedPackAsync(db);
        pack.StartDate = Today.AddDays(-1);
        pack.EndDate = Today.AddDays(20);
        pack.Status = SubscriptionStatus.Active;
        pack.SessionsUsed = 5;
        await db.SaveChangesAsync();

        var bikeBooking = await Book(
            db, pack, await AddSessionAsync(db, daysAhead: 2, activity: ActivityType.Aquabike));
        var powerSession = await AddSessionAsync(db, daysAhead: 3, activity: ActivityType.Aquapower);
        var options = await new BookingService(db, new SessionService(db))
            .GetOptionsAsync(pack.ClientId, powerSession.Id, default);
        var powerBooking = await Book(db, pack, powerSession);

        Assert.Equal(BookingFailure.NoCredits, bikeBooking.Failure);
        Assert.Equal(5, Assert.Single(options.Options!.Options).RemainingSessions);
        Assert.Equal(4, powerBooking.Booking!.RemainingCredits);
        Assert.Equal(6, pack.SessionsUsed);
        Assert.Equal(1, pack.SecondarySessionsUsed);
    }

    [Fact]
    public async Task CancellingMixedPackReservationRestoresOnlyThatActivityCredit()
    {
        await using var db = CreateDatabase();
        var pack = await AddMixedPackAsync(db);
        pack.StartDate = Today.AddDays(-1);
        pack.EndDate = Today.AddDays(20);
        pack.Status = SubscriptionStatus.Active;
        pack.SessionsUsed = 3;
        pack.SecondarySessionsUsed = 1;
        await db.SaveChangesAsync();
        var session = await AddSessionAsync(db, daysAhead: 3, activity: ActivityType.Aquapower);
        await Book(db, pack, session);

        var cancelled = await new SessionService(db)
            .CancelClientReservationAsync(pack.ClientId, session.Id, false, default);
        var listed = Assert.Single(await new SubscriptionService(db).GetCurrentAsync(pack.ClientId));

        Assert.Equal(CancelClientReservationStatus.Cancelled, cancelled.Status);
        Assert.Equal(3, pack.SessionsUsed);
        Assert.Equal(1, pack.SecondarySessionsUsed);
        Assert.Equal(
            [
                new SubscriptionActivityBalance(ActivityType.Aquabike, 5, 3),
                new SubscriptionActivityBalance(ActivityType.Aquapower, 5, 4)
            ],
            listed.ActivityBalances);
    }

    [Fact]
    public async Task MixedPackValidityAccountsForClosuresOfEitherActivity()
    {
        await using var db = CreateDatabase();
        var pack = await AddMixedPackAsync(db);
        db.Closures.Add(new Closure
        {
            ActivityType = ActivityType.Aquapower,
            StartDate = Today.AddDays(20),
            EndDate = Today.AddDays(20)
        });
        await db.SaveChangesAsync();

        var result = await Book(
            db, pack, await AddSessionAsync(db, daysAhead: 10, activity: ActivityType.Aquabike), pack.Id);

        Assert.Null(result.Failure);
        Assert.Equal(Today.AddDays(116), pack.EndDate);
    }

    private static Task<BookingResult> Book(
        AppDbContext db, Subscription pack, Session session, int? subscriptionId = null) =>
        new BookingService(db, new SessionService(db))
            .BookAsync(pack.ClientId, session.Id, subscriptionId, default);

    // 10 sessions, 5 weeks, never used.
    private static async Task<Subscription> AddPackAsync(AppDbContext db)
    {
        var pack = new Subscription
        {
            Client = new User
            {
                Role = Role.Client,
                FirstName = "Camille",
                LastName = "Dupont",
                Email = "camille@example.com"
            },
            Plan = new SubscriptionPlan
            {
                ActivityType = ActivityType.Aquabike,
                Name = "10 séances - 5 semaines",
                Price = 100,
                SessionCount = 10,
                ValidityDuration = 5,
                DurationUnit = DurationUnit.Week
            },
            Status = SubscriptionStatus.Inactive,
            PaymentMethod = PaymentMethod.Online
        };
        db.Subscriptions.Add(pack);
        await db.SaveChangesAsync();
        return pack;
    }

    private static async Task<Subscription> AddMixedPackAsync(AppDbContext db)
    {
        var pack = new Subscription
        {
            Client = new User
            {
                Role = Role.Client,
                FirstName = "Camille",
                LastName = "Dupont",
                Email = "mixed@example.com"
            },
            Plan = new SubscriptionPlan
            {
                ActivityType = ActivityType.Aquabike,
                SecondaryActivityType = ActivityType.Aquapower,
                Name = "5 Aquabike + 5 Aquapower",
                Price = 130,
                SessionCount = 10,
                SecondarySessionCount = 5,
                ValidityDuration = 15,
                DurationUnit = DurationUnit.Week
            },
            Status = SubscriptionStatus.Inactive,
            PaymentMethod = PaymentMethod.Online
        };
        db.Subscriptions.Add(pack);
        await db.SaveChangesAsync();
        return pack;
    }

    private static async Task<Session> AddSessionAsync(
        AppDbContext db, int daysAhead, ActivityType activity = ActivityType.Aquabike)
    {
        var session = new Session
        {
            ActivityType = activity,
            // Noon UTC falls on the same day in Brussels.
            StartsAt = Today.AddDays(daysAhead).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
            MaxParticipants = 16
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    // CancelSessionAsync opens a transaction, which the in-memory provider ignores.
    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
}
