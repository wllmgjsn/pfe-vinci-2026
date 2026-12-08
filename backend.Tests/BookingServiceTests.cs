using backend.Data;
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

        var saved = await closures.SaveAsync(
            null, new(Today.AddDays(3), Today.AddDays(9), "Vidange"), default);
        var extendedEnd = pack.EndDate;
        await closures.DeleteAsync(saved.Closure!.Id, default);

        Assert.Equal(Today.AddDays(37), extendedEnd);
        Assert.Equal(Today.AddDays(30), pack.EndDate);
        Assert.Equal(0, pack.ClosureDays);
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

    private static async Task<Session> AddSessionAsync(AppDbContext db, int daysAhead)
    {
        var session = new Session
        {
            ActivityType = ActivityType.Aquabike,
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
