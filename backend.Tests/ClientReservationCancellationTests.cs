using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class ClientReservationCancellationTests
{
    private static readonly TimeZoneInfo Brussels =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    [Fact]
    public async Task CancellingBeforeTheDeadlineRestoresCreditAndNotifiesAdministrators()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session, admin) = await SeedAsync(db, new DateTime(2026, 12, 10, 9, 0, 0));
        db.ChangeTracker.Clear();
        var service = new SessionService(db, AtBrusselsTime(2026, 12, 9, 19, 59));

        var result = await service.CancelClientReservationAsync(
            client.Id, session.Id, confirmAfterDeadline: false, CancellationToken.None);

        Assert.Equal(CancelClientReservationStatus.Cancelled, result.Status);
        Assert.True(result.CreditRestored);
        Assert.Equal(0, (await db.Subscriptions.FindAsync(subscription.Id))!.SessionsUsed);
        Assert.Equal(ReservationStatus.Cancelled, (await db.Reservations.SingleAsync()).Status);
        var notification = Assert.Single(db.Notifications);
        Assert.Equal(admin.Id, notification.RecipientId);
        Assert.Contains("restituée", notification.Message);
    }

    [Fact]
    public async Task CancellingTheOnlyReservationOfAPackClearsItsValidity()
    {
        await using var db = CreateDatabase();
        // Far in the future: the period is recomputed against the real clock.
        var (client, subscription, session, _) = await SeedAsync(db, new DateTime(2099, 12, 10, 9, 0, 0));
        subscription.StartDate = new DateOnly(2099, 12, 10);
        subscription.EndDate = new DateOnly(2100, 1, 14);
        subscription.Status = SubscriptionStatus.Inactive;
        await db.SaveChangesAsync();

        await new SessionService(db, AtBrusselsTime(2099, 12, 9, 19, 0))
            .CancelClientReservationAsync(
                client.Id, session.Id, confirmAfterDeadline: false, CancellationToken.None);

        Assert.Null(subscription.StartDate);
        Assert.Null(subscription.EndDate);
        Assert.Equal(SubscriptionStatus.Inactive, subscription.Status);
    }

    [Fact]
    public async Task LateCancellationRequiresConfirmationAndDoesNotRestoreCredit()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session, admin) = await SeedAsync(db, new DateTime(2026, 12, 10, 9, 0, 0));
        var service = new SessionService(db, AtBrusselsTime(2026, 12, 9, 20, 0));

        var firstAttempt = await service.CancelClientReservationAsync(
            client.Id, session.Id, confirmAfterDeadline: false, CancellationToken.None);

        Assert.Equal(CancelClientReservationStatus.ConfirmationRequired, firstAttempt.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Confirmed, (await db.Reservations.SingleAsync()).Status);
        Assert.Empty(db.Notifications);

        var confirmed = await service.CancelClientReservationAsync(
            client.Id, session.Id, confirmAfterDeadline: true, CancellationToken.None);

        Assert.Equal(CancelClientReservationStatus.Cancelled, confirmed.Status);
        Assert.False(confirmed.CreditRestored);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.LateCancelled, (await db.Reservations.SingleAsync()).Status);
        var notification = Assert.Single(db.Notifications);
        Assert.Equal(admin.Id, notification.RecipientId);
        Assert.Contains("Aucun crédit", notification.Message);
    }

    [Fact]
    public async Task EveningCancellationDeadlineIsNoonOnTheSameDay()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session, _) = await SeedAsync(db, new DateTime(2026, 12, 10, 18, 30, 0));
        var service = new SessionService(db, AtBrusselsTime(2026, 12, 10, 12, 0));

        var result = await service.CancelClientReservationAsync(
            client.Id, session.Id, confirmAfterDeadline: false, CancellationToken.None);

        Assert.Equal(CancelClientReservationStatus.ConfirmationRequired, result.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Confirmed, (await db.Reservations.SingleAsync()).Status);
    }

    [Fact]
    public async Task ClientCannotCancelAnotherClientsReservation()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session, _) = await SeedAsync(db, new DateTime(2026, 12, 10, 9, 0, 0));
        var otherClient = new User { Role = Role.Client, FirstName = "Sam", LastName = "Autre" };
        db.Users.Add(otherClient);
        await db.SaveChangesAsync();

        var result = await new SessionService(db, AtBrusselsTime(2026, 12, 9, 19, 0))
            .CancelClientReservationAsync(
                otherClient.Id, session.Id, confirmAfterDeadline: true, CancellationToken.None);

        Assert.Equal(CancelClientReservationStatus.ReservationNotFound, result.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Confirmed, (await db.Reservations.SingleAsync()).Status);
        Assert.Empty(db.Notifications);
    }

    private static async Task<(User Client, Subscription Subscription, Session Session, User Admin)> SeedAsync(
        AppDbContext db,
        DateTime localSessionStart)
    {
        var client = new User { Role = Role.Client, FirstName = "Camille", LastName = "Client" };
        var admin = new User { Role = Role.Admin, FirstName = "Valérie", LastName = "Admin" };
        var plan = new SubscriptionPlan
        {
            Name = "Pack",
            ActivityType = ActivityType.Aquabike,
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 5,
            DurationUnit = DurationUnit.Week
        };
        db.Users.AddRange(client, admin);
        db.SubscriptionPlans.Add(plan);
        await db.SaveChangesAsync();

        var subscription = new Subscription
        {
            ClientId = client.Id,
            PlanId = plan.Id,
            SessionsUsed = 1,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        var session = new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(localSessionStart, DateTimeKind.Unspecified),
                Brussels)
        };
        db.Subscriptions.Add(subscription);
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        db.Reservations.Add(new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        });
        await db.SaveChangesAsync();

        return (client, subscription, session, admin);
    }

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static TimeProvider AtBrusselsTime(int year, int month, int day, int hour, int minute)
    {
        var local = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(local, Brussels);
        return new FixedTimeProvider(new DateTimeOffset(utc));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
