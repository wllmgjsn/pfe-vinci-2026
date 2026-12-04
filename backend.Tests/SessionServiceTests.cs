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

    [Fact]
    public async Task CancellingFutureSessionCancelsReservationsRefundsSubscriptionAndNotifiesClient()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        var reservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        };
        subscription.SessionsUsed = 1;
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var result = await service.CancelSessionAsync(
            session.Id, "Coach malade", CancellationToken.None);

        Assert.Equal(CancelSessionStatus.Cancelled, result.Status);
        Assert.Equal(SessionStatus.Cancelled, session.Status);
        Assert.Equal("Coach malade", session.CancellationReason);
        Assert.Equal(ReservationStatus.Cancelled, reservation.Status);
        Assert.Equal(0, subscription.SessionsUsed);
        var notification = await db.Notifications.SingleAsync();
        Assert.Equal(client.Id, notification.RecipientId);
        Assert.Contains("Coach malade", notification.Message);
    }

    [Fact]
    public async Task RepeatedCancellationDoesNotRefundTwiceOrDecrementBelowZero()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        db.Reservations.Add(new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        });
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var first = await service.CancelSessionAsync(
            session.Id, "Problème technique", CancellationToken.None);
        var second = await service.CancelSessionAsync(
            session.Id, "Autre motif", CancellationToken.None);

        Assert.Equal(CancelSessionStatus.Cancelled, first.Status);
        Assert.Equal(CancelSessionStatus.SessionAlreadyCancelled, second.Status);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.Single(await db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task CancellationRejectsStartedSessionsWithoutChangingReservationsOrCredits()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        session.StartsAt = DateTime.UtcNow.AddMinutes(-1);
        subscription.SessionsUsed = 1;
        var reservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var result = await service.CancelSessionAsync(
            session.Id, "Coach malade", CancellationToken.None);

        Assert.Equal(CancelSessionStatus.SessionStarted, result.Status);
        Assert.Equal(SessionStatus.Scheduled, session.Status);
        Assert.Equal(ReservationStatus.Confirmed, reservation.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Empty(await db.Notifications.ToListAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CancellationRequiresNonBlankReason(string reason)
    {
        await using var db = CreateDatabase();
        var (_, session, _) = await SeedClientAndSession(db);
        var service = new SessionService(db);

        var result = await service.CancelSessionAsync(session.Id, reason, CancellationToken.None);

        Assert.Equal(CancelSessionStatus.InvalidReason, result.Status);
        Assert.Equal(SessionStatus.Scheduled, session.Status);
    }

    [Fact]
    public async Task RemovesOnlyTargetConfirmedReservationAndRefundsItOnce()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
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
            SessionsUsed = 1,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Cash
        };
        db.AddRange(otherClient, otherPlan, otherSubscription);
        subscription.SessionsUsed = 1;
        await db.SaveChangesAsync();
        var targetReservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        };
        var otherReservation = new Reservation
        {
            ClientId = otherClient.Id,
            SessionId = session.Id,
            SubscriptionId = otherSubscription.Id
        };
        db.Reservations.AddRange(targetReservation, otherReservation);
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var removed = await service.RemoveClientFromSessionAsync(
            session.Id, client.Id, CancellationToken.None);
        var repeated = await service.RemoveClientFromSessionAsync(
            session.Id, client.Id, CancellationToken.None);

        Assert.Equal(RemoveClientFromSessionStatus.Removed, removed.Status);
        Assert.Equal(RemoveClientFromSessionStatus.ReservationAlreadyCancelled, repeated.Status);
        Assert.Equal(ReservationStatus.Cancelled, targetReservation.Status);
        Assert.Equal(ReservationStatus.Confirmed, otherReservation.Status);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.Equal(1, otherSubscription.SessionsUsed);
        var notification = await db.Notifications.SingleAsync();
        Assert.Equal(client.Id, notification.RecipientId);
        Assert.Contains("retirée", notification.Message);
    }

    [Fact]
    public async Task RefundDoesNotMakeSubscriptionCounterNegative()
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        var reservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();

        var result = await new SessionService(db).RemoveClientFromSessionAsync(
            session.Id, client.Id, CancellationToken.None);

        Assert.Equal(RemoveClientFromSessionStatus.Removed, result.Status);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Cancelled, reservation.Status);
    }

    [Theory]
    [InlineData(ReservationStatus.Present)]
    [InlineData(ReservationStatus.Absent)]
    public async Task DoesNotRemoveReservationAfterAttendanceWasRecorded(ReservationStatus status)
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        subscription.SessionsUsed = 1;
        var reservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id,
            Status = status
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();

        var result = await new SessionService(db).RemoveClientFromSessionAsync(
            session.Id, client.Id, CancellationToken.None);

        Assert.Equal(RemoveClientFromSessionStatus.AttendanceAlreadyRecorded, result.Status);
        Assert.Equal(status, reservation.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Empty(await db.Notifications.ToListAsync());
    }

    [Theory]
    [InlineData(SessionStatus.Cancelled, false)]
    [InlineData(SessionStatus.Scheduled, true)]
    public async Task DoesNotRemoveReservationFromCancelledOrStartedSession(
        SessionStatus status,
        bool hasStarted)
    {
        await using var db = CreateDatabase();
        var (client, session, subscription) = await SeedClientAndSession(db);
        session.Status = status;
        if (hasStarted)
        {
            session.StartsAt = DateTime.UtcNow.AddMinutes(-1);
        }

        subscription.SessionsUsed = 1;
        var reservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();

        var result = await new SessionService(db).RemoveClientFromSessionAsync(
            session.Id, client.Id, CancellationToken.None);

        Assert.Equal(RemoveClientFromSessionStatus.SessionUnavailable, result.Status);
        Assert.Equal(ReservationStatus.Confirmed, reservation.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Empty(await db.Notifications.ToListAsync());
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
