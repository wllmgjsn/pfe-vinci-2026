using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class BookingHorizonTests
{
    private static readonly DateOnly Today = SessionGenerator.TodayInBrussels();
    private static readonly DateOnly LastBookableDay = Today.AddMonths(BookingService.MaxMonthsAhead);

    [Fact]
    public async Task AClientBooksWithASubscriptionUpToThreeMonthsAheadButNotADayLater()
    {
        await using var db = CreateDatabase();
        var pack = await AddYearPackAsync(db);
        var lastDay = await AddSessionAsync(db, LastBookableDay);
        var dayAfter = await AddSessionAsync(db, LastBookableDay.AddDays(1));
        var bookings = new BookingService(db, new SessionService(db));

        var tooFar = await bookings.BookAsync(pack.ClientId, dayAfter.Id, pack.Id, default);
        var booked = await bookings.BookAsync(pack.ClientId, lastDay.Id, pack.Id, default);

        Assert.Equal(BookingFailure.TooFarAhead, tooFar.Failure);
        Assert.Null(booked.Failure);
        Assert.Equal(1, pack.SessionsUsed);
    }

    [Fact]
    public async Task ASingleSessionIsSoldUpToThreeMonthsAheadButNotADayLater()
    {
        await using var db = CreateDatabase();
        var client = await AddClientAsync(db);
        await AddSingleSessionPlanAsync(db);
        var lastDay = await AddSessionAsync(db, LastBookableDay);
        var dayAfter = await AddSessionAsync(db, LastBookableDay.AddDays(1));
        var bookings = new BookingService(db, new SessionService(db));

        var previewTooFar = await bookings.PreviewSingleSessionAsync(client.Id, dayAfter.Id, default);
        var tooFar = await bookings.BookSingleSessionAsync(client.Id, dayAfter.Id, default);
        var booked = await bookings.BookSingleSessionAsync(client.Id, lastDay.Id, default);

        Assert.Equal(BookingFailure.TooFarAhead, previewTooFar.Failure);
        Assert.Equal(BookingFailure.TooFarAhead, tooFar.Failure);
        Assert.Null(booked.Failure);
        Assert.Single(db.Reservations);
    }

    [Fact]
    public async Task StaffCanAddAClientToASessionMoreThanThreeMonthsAhead()
    {
        await using var db = CreateDatabase();
        var pack = await AddYearPackAsync(db);
        var farAway = await AddSessionAsync(db, LastBookableDay.AddDays(1));

        var result = await new SessionService(db)
            .AddClientToSessionAsync(farAway.Id, pack.ClientId, confirmOverride: true, default);

        Assert.Equal(AddClientToSessionStatus.Added, result.Status);
        Assert.Single(db.Reservations);
    }

    [Fact]
    public async Task AClientAndAVisitorScheduleStopThreeMonthsAheadWhileStaffSeesEverySession()
    {
        await using var db = CreateDatabase();
        var pack = await AddYearPackAsync(db);
        await AddSingleSessionPlanAsync(db);
        var lastDay = await AddSessionAsync(db, LastBookableDay);
        var dayAfter = await AddSessionAsync(db, LastBookableDay.AddDays(1));
        var sessions = new SessionService(db);

        var clientSchedule = await sessions.GetSchedule(pack.ClientId);
        var visitorSchedule = await sessions.GetSchedule();
        var staffSchedule = await sessions.GetSchedule(limitToBookingHorizon: false);

        Assert.Equal([lastDay.Id], visitorSchedule.Select(s => s.Id).ToList());
        var bookable = Assert.Single(clientSchedule);
        Assert.Equal(lastDay.Id, bookable.Id);
        Assert.NotNull(bookable.SingleSessionPrice);
        Assert.Equal([lastDay.Id, dayAfter.Id], staffSchedule.Select(s => s.Id).ToList());
    }

    private static async Task<User> AddClientAsync(AppDbContext db)
    {
        var client = new User { Role = Role.Client, FirstName = "Camille", LastName = "Dupont", Email = "camille@example.com" };
        db.Users.Add(client);
        await db.SaveChangesAsync();
        return client;
    }

    private static async Task<Subscription> AddYearPackAsync(AppDbContext db)
    {
        var pack = new Subscription
        {
            Client = await AddClientAsync(db),
            Plan = new SubscriptionPlan
            {
                ActivityType = ActivityType.Aquabike,
                Name = "40 séances - 12 mois",
                Price = 420,
                SessionCount = 40,
                ValidityDuration = 12,
                DurationUnit = DurationUnit.Month
            },
            Status = SubscriptionStatus.Inactive,
            PaymentMethod = PaymentMethod.Online
        };
        db.Subscriptions.Add(pack);
        await db.SaveChangesAsync();
        return pack;
    }

    private static async Task AddSingleSessionPlanAsync(AppDbContext db)
    {
        db.SubscriptionPlans.Add(new SubscriptionPlan
        {
            ActivityType = ActivityType.Aquabike,
            Name = "1 séance",
            Price = 17,
            SessionCount = 1,
            ValidityDuration = 0,
            DurationUnit = DurationUnit.Week
        });
        await db.SaveChangesAsync();
    }

    private static async Task<Session> AddSessionAsync(AppDbContext db, DateOnly date)
    {
        var session = new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
            MaxParticipants = 16
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
}
