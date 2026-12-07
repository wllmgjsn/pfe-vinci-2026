using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace backend.Tests;

public sealed class ReservationHistoryServiceTests
{
    [Fact]
    public async Task UpcomingReturnsConfirmedScheduledReservationsForTheClientInDateOrder()
    {
        await using var db = CreateDatabase();
        var client = new User { Role = Role.Client, FirstName = "Camille", LastName = "Client" };
        var otherClient = new User { Role = Role.Client, FirstName = "Sam", LastName = "Autre" };
        var plan = new SubscriptionPlan
        {
            Name = "Pack",
            ActivityType = ActivityType.Aquabike,
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 5,
            DurationUnit = DurationUnit.Week
        };
        db.Users.AddRange(client, otherClient);
        db.SubscriptionPlans.Add(plan);
        await db.SaveChangesAsync();

        var subscription = new Subscription
        {
            ClientId = client.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        var otherSubscription = new Subscription
        {
            ClientId = otherClient.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        db.Subscriptions.AddRange(subscription, otherSubscription);
        await db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        var later = await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(2), ReservationStatus.Confirmed);
        var sooner = await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(1), ReservationStatus.Confirmed);
        await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(3), ReservationStatus.Cancelled);
        var cancelledSession = await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(4), ReservationStatus.Confirmed);
        cancelledSession.Session.Status = SessionStatus.Cancelled;
        await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(-1), ReservationStatus.Confirmed);
        await AddReservation(
            db, otherClient.Id, otherSubscription.Id, now.AddDays(1), ReservationStatus.Confirmed);

        var upcoming = await new ReservationHistoryService(db)
            .GetUpcomingForClientAsync(client.Id, CancellationToken.None);

        Assert.Collection(
            upcoming,
            first => Assert.Equal(sooner.Session.StartsAt, first.StartsAt),
            second => Assert.Equal(later.Session.StartsAt, second.StartsAt));
    }

    [Fact]
    public async Task HistoryReturnsPastAndCancelledReservationsForOnlyTheClientInDateOrder()
    {
        await using var db = CreateDatabase();
        var client = new User { Role = Role.Client, FirstName = "Camille", LastName = "Client" };
        var otherClient = new User { Role = Role.Client, FirstName = "Sam", LastName = "Autre" };
        var plan = new SubscriptionPlan
        {
            Name = "Pack",
            ActivityType = ActivityType.Aquabike,
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 5,
            DurationUnit = DurationUnit.Week
        };
        db.Users.AddRange(client, otherClient);
        db.SubscriptionPlans.Add(plan);
        await db.SaveChangesAsync();

        var subscription = new Subscription
        {
            ClientId = client.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        var otherSubscription = new Subscription
        {
            ClientId = otherClient.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        db.Subscriptions.AddRange(subscription, otherSubscription);
        await db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        var cancelledFuture = await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(2), ReservationStatus.Cancelled);
        var pastConfirmed = await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(-1), ReservationStatus.Confirmed);
        var pastPresent = await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(-3), ReservationStatus.Present);
        await AddReservation(
            db, client.Id, subscription.Id, now.AddDays(1), ReservationStatus.Confirmed);
        await AddReservation(
            db, otherClient.Id, otherSubscription.Id, now.AddDays(-4), ReservationStatus.Absent);

        var history = await new ReservationHistoryService(db)
            .GetForClientAsync(client.Id, CancellationToken.None);

        Assert.Collection(
            history,
            first =>
            {
                Assert.Equal(cancelledFuture.Session.StartsAt, first.StartsAt);
                Assert.Equal(ActivityType.Aquabike, first.ActivityType);
                Assert.Equal(ReservationStatus.Cancelled, first.Status);
            },
            second =>
            {
                Assert.Equal(pastConfirmed.Session.StartsAt, second.StartsAt);
                Assert.Equal(ReservationStatus.Confirmed, second.Status);
            },
            third =>
            {
                Assert.Equal(pastPresent.Session.StartsAt, third.StartsAt);
                Assert.Equal(ReservationStatus.Present, third.Status);
            });
    }

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static async Task<Reservation> AddReservation(
        AppDbContext db,
        int clientId,
        int subscriptionId,
        DateTime startsAt,
        ReservationStatus status)
    {
        var reservation = new Reservation
        {
            ClientId = clientId,
            SubscriptionId = subscriptionId,
            Session = new Session
            {
                ActivityType = ActivityType.Aquabike,
                StartsAt = startsAt,
                Status = SessionStatus.Scheduled
            },
            Status = status
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();
        return reservation;
    }
}
