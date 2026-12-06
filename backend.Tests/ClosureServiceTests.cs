using backend.Contracts.Closures;
using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class ClosureServiceTests
{
    private static readonly DateOnly Today = SessionGenerator.TodayInBrussels();
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    [Fact]
    public async Task CreatingAClosureCancelsRefundsAndNotifiesTheSessionsOfThePeriod()
    {
        await using var db = CreateDatabase();
        var subscription = await AddSubscriptionAsync(db, sessionsUsed: 2);
        var inside = await AddSessionAsync(db, Today.AddDays(11));
        var outside = await AddSessionAsync(db, Today.AddDays(20));
        await AddReservationAsync(db, inside, subscription);

        var result = await CreateService(db).SaveAsync(
            null, new ClosureRequest(Today.AddDays(10), Today.AddDays(12), "Vacances"), CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Saved, result.Status);
        Assert.Equal(1, result.CancelledSessions);
        Assert.Equal(1, result.NotifiedClients);
        Assert.Equal(SessionStatus.Cancelled, inside.Status);
        Assert.Equal("Fermeture : Vacances", inside.CancellationReason);
        Assert.Equal(SessionStatus.Scheduled, outside.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Cancelled, (await db.Reservations.SingleAsync()).Status);
        Assert.Single(db.Notifications);
        Assert.Single(db.Closures);
    }

    [Fact]
    public async Task ImpactCountsScheduledSessionsAndTheirActiveReservations()
    {
        await using var db = CreateDatabase();
        var subscription = await AddSubscriptionAsync(db, sessionsUsed: 1);
        var session = await AddSessionAsync(db, Today.AddDays(11));
        await AddSessionAsync(db, Today.AddDays(11), SessionStatus.Cancelled);
        await AddReservationAsync(db, session, subscription);

        var impact = await CreateService(db).GetImpactAsync(
            Today.AddDays(10), Today.AddDays(12), CancellationToken.None);

        Assert.Equal(1, impact.Sessions);
        Assert.Equal(1, impact.Clients);
    }

    [Fact]
    public async Task OverlappingAnotherClosureIsAConflictThatNamesIt()
    {
        await using var db = CreateDatabase();
        db.Closures.Add(new Closure { StartDate = Today.AddDays(10), EndDate = Today.AddDays(15), Reason = "Noël" });
        await db.SaveChangesAsync();

        var result = await CreateService(db).SaveAsync(
            null, new ClosureRequest(Today.AddDays(14), Today.AddDays(20), "Travaux"), CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Conflict, result.Status);
        Assert.Contains("Noël", result.Error);
        Assert.Single(db.Closures);
    }

    [Fact]
    public async Task AClosureCannotEndInThePastNorStartAfterItsEnd()
    {
        await using var db = CreateDatabase();
        var service = CreateService(db);

        var past = await service.SaveAsync(
            null, new ClosureRequest(Today.AddDays(-5), Today.AddDays(-1), "Passé"), CancellationToken.None);
        var reversed = await service.SaveAsync(
            null, new ClosureRequest(Today.AddDays(5), Today.AddDays(4), "Inversé"), CancellationToken.None);
        var noReason = await service.SaveAsync(
            null, new ClosureRequest(Today.AddDays(5), Today.AddDays(6), "  "), CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Invalid, past.Status);
        Assert.Equal(SaveClosureStatus.Invalid, reversed.Status);
        Assert.Equal(SaveClosureStatus.Invalid, noReason.Status);
        Assert.Empty(db.Closures);
    }

    [Fact]
    public async Task ShorteningOrDeletingAClosureDoesNotReopenCancelledSessions()
    {
        await using var db = CreateDatabase();
        var session = await AddSessionAsync(db, Today.AddDays(12));
        var service = CreateService(db);
        var created = await service.SaveAsync(
            null, new ClosureRequest(Today.AddDays(10), Today.AddDays(12), "Vacances"), CancellationToken.None);

        var shortened = await service.SaveAsync(
            created.Closure!.Id, new ClosureRequest(Today.AddDays(10), Today.AddDays(11), "Vacances"), CancellationToken.None);
        Assert.Equal(SaveClosureStatus.Saved, shortened.Status);
        Assert.Equal(SessionStatus.Cancelled, session.Status);

        Assert.True(await service.DeleteAsync(created.Closure.Id, CancellationToken.None));
        Assert.Equal(SessionStatus.Cancelled, session.Status);
        Assert.Empty(db.Closures);
    }

    private static ClosureService CreateService(AppDbContext db) => new(db, new SessionService(db));

    private static AppDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings =>
                warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<Session> AddSessionAsync(
        AppDbContext db, DateOnly date, SessionStatus status = SessionStatus.Scheduled)
    {
        var session = new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = TimeZoneInfo.ConvertTimeToUtc(
                date.ToDateTime(new TimeOnly(18, 30), DateTimeKind.Unspecified), Brussels),
            Status = status
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    private static async Task<Subscription> AddSubscriptionAsync(AppDbContext db, int sessionsUsed)
    {
        var client = new User
        {
            Role = Role.Client,
            FirstName = "Camille",
            LastName = "Dupont",
            Email = "camille@example.com"
        };
        var plan = new SubscriptionPlan
        {
            ActivityType = ActivityType.Aquabike,
            Name = "10 séances - 5 semaines",
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 5,
            DurationUnit = DurationUnit.Week
        };
        var subscription = new Subscription
        {
            Client = client,
            Plan = plan,
            PricePaid = plan.Price,
            StartDate = Today,
            EndDate = Today.AddDays(35),
            SessionsUsed = sessionsUsed,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return subscription;
    }

    private static async Task AddReservationAsync(AppDbContext db, Session session, Subscription subscription)
    {
        db.Reservations.Add(new Reservation
        {
            ClientId = subscription.ClientId,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        });
        await db.SaveChangesAsync();
    }
}
