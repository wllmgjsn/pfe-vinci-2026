using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class SessionServiceTests
{
    [Fact]
    public async Task FullSessionRequiresConfirmationAndCanBeOverriddenWithAValidSubscription()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db, maxParticipants: 1);
        var otherClient = CreateClient("other@example.com");
        var otherPlan = new SubscriptionPlan
        {
            ActivityType = ActivityType.Aquabike,
            Name = "Forfait du second client",
            Price = 50,
            SessionCount = 10,
            ValidityDuration = 1,
            DurationUnit = DurationUnit.Month
        };
        var otherSubscription = new Subscription
        {
            Client = otherClient,
            Plan = otherPlan,
            PricePaid = 50,
            StartDate = DateOnly.FromDateTime(session.StartsAt).AddDays(-1),
            EndDate = DateOnly.FromDateTime(session.StartsAt).AddDays(30),
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Cash
        };
        db.Users.Add(otherClient);
        db.SubscriptionPlans.Add(otherPlan);
        db.Subscriptions.Add(otherSubscription);
        await db.SaveChangesAsync();
        db.Reservations.Add(new Reservation
        {
            ClientId = otherClient.Id,
            SessionId = session.Id,
            SubscriptionId = otherSubscription.Id
        });
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var warning = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: false, CancellationToken.None);

        Assert.Equal(AddClientToSessionStatus.ConfirmationRequired, warning.Status);
        Assert.Contains(warning.Warnings!, text => text.Contains("complète"));
        Assert.Equal(0, subscription.SessionsUsed);

        var added = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);

        Assert.Equal(AddClientToSessionStatus.Added, added.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(2, await db.Reservations.CountAsync());
    }

    [Fact]
    public async Task ConfirmationCannotCreateReservationWithoutAValidSubscription()
    {
        await using var db = CreateDatabase();
        var (client, session, _) = await SeedClientAndSession(db);
        db.Subscriptions.RemoveRange(db.Subscriptions);
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var warning = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: false, CancellationToken.None);
        var confirmed = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);

        Assert.Equal(AddClientToSessionStatus.ConfirmationRequired, warning.Status);
        Assert.Equal(AddClientToSessionStatus.SubscriptionRequired, confirmed.Status);
        Assert.Empty(await db.Reservations.ToListAsync());
    }

    [Fact]
    public async Task RejectsExpiredOrExhaustedSubscriptions()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        var service = new SessionService(db);

        subscription.Status = SubscriptionStatus.Expired;
        await db.SaveChangesAsync();
        var expired = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);

        subscription.Status = SubscriptionStatus.Active;
        subscription.SessionsUsed = subscription.Plan.SessionCount;
        await db.SaveChangesAsync();
        var exhausted = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);

        Assert.Equal(AddClientToSessionStatus.SubscriptionRequired, expired.Status);
        Assert.Equal(AddClientToSessionStatus.SubscriptionRequired, exhausted.Status);
        Assert.Empty(await db.Reservations.ToListAsync());
    }

    [Fact]
    public async Task RejectsCancelledAndPastSessions()
    {
        await using var db = CreateDatabase();
        var (client, session, _) = await SeedClientAndSession(db);
        var service = new SessionService(db);

        session.Status = SessionStatus.Cancelled;
        await db.SaveChangesAsync();
        var cancelled = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);

        session.Status = SessionStatus.Scheduled;
        session.StartsAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        var past = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);

        Assert.Equal(AddClientToSessionStatus.SessionUnavailable, cancelled.Status);
        Assert.Equal(AddClientToSessionStatus.SessionUnavailable, past.Status);
        Assert.Empty(await db.Reservations.ToListAsync());
    }

    [Fact]
    public async Task RejectsDuplicateAndReactivatesPreviouslyCancelledReservation()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        var reservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id,
            Status = ReservationStatus.Confirmed
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var duplicate = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: true, CancellationToken.None);
        Assert.Equal(AddClientToSessionStatus.AlreadyReserved, duplicate.Status);
        Assert.Equal(0, subscription.SessionsUsed);

        reservation.Status = ReservationStatus.Cancelled;
        await db.SaveChangesAsync();
        var reactivated = await service.AddClientToSessionAsync(
            session.Id, client.Id, confirmOverride: false, CancellationToken.None);

        Assert.Equal(AddClientToSessionStatus.Added, reactivated.Status);
        Assert.Equal(ReservationStatus.Confirmed, reservation.Status);
        Assert.Equal(1, await db.Reservations.CountAsync());
        Assert.Equal(1, subscription.SessionsUsed);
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

    private static async Task<(User Client, Session Session, Subscription Subscription)>
        SeedClientAndSession(AppDbContext db, int maxParticipants = 4)
    {
        var startsAt = DateTime.UtcNow.AddDays(2);
        var sessionDate = DateOnly.FromDateTime(startsAt);
        var client = CreateClient("client@example.com");
        var plan = new SubscriptionPlan
        {
            ActivityType = ActivityType.Aquabike,
            Name = "Forfait de test",
            Price = 50,
            SessionCount = 10,
            ValidityDuration = 1,
            DurationUnit = DurationUnit.Month
        };
        var subscription = new Subscription
        {
            Client = client,
            Plan = plan,
            PricePaid = 50,
            StartDate = sessionDate.AddDays(-1),
            EndDate = sessionDate.AddDays(30),
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Cash
        };
        var session = new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = startsAt,
            MaxParticipants = maxParticipants
        };
        db.AddRange(client, plan, subscription, session);
        await db.SaveChangesAsync();
        return (client, session, subscription);
    }

    private static User CreateClient(string email) => new()
    {
        Role = Role.Client,
        FirstName = "Camille",
        LastName = "Dupont",
        Email = email
    };
}
