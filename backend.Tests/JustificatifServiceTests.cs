using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class JustificatifServiceTests
{
    private static readonly TimeZoneInfo Brussels =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    private static readonly byte[] Pdf = [1, 2, 3, 4];

    [Fact]
    public async Task LateCancellationWithAJustificationKeepsItPendingAndTheCreditConsumed()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db);

        await CancelLateAsync(db, client, session, withJustification: true);

        var reservation = await db.Reservations.SingleAsync();
        Assert.Equal(ReservationStatus.LateCancelled, reservation.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        var justificatif = await db.Justificatifs.SingleAsync();
        Assert.Null(justificatif.Accepted);
        Assert.Equal("Certificat médical", justificatif.Comment);
        Assert.Equal(Pdf, justificatif.Proof);
        Assert.Equal("application/pdf", justificatif.ProofContentType);
    }

    [Fact]
    public async Task EarlyCancellationIgnoresTheJustification()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db);

        var result = await new SessionService(db, AtBrusselsTime(2026, 12, 9, 10, 0))
            .CancelClientReservationAsync(
                client.Id, session.Id, confirmAfterDeadline: false, CancellationToken.None, Justification());

        Assert.True(result.CreditRestored);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Cancelled, (await db.Reservations.SingleAsync()).Status);
        Assert.Empty(db.Justificatifs);
    }

    [Fact]
    public async Task AcceptingRestoresTheCreditDeletesTheFileAndNotifiesTheClient()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db);
        await CancelLateAsync(db, client, session, withJustification: true);

        var status = await ServiceFor(db).DecideAsync(client.Id, session.Id, accepted: true, CancellationToken.None);

        Assert.Equal(JustificatifDecisionStatus.Decided, status);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Cancelled, (await db.Reservations.SingleAsync()).Status);
        var justificatif = await db.Justificatifs.SingleAsync();
        Assert.True(justificatif.Accepted);
        Assert.NotNull(justificatif.ReviewedAt);
        Assert.Null(justificatif.Proof);
        var notification = Assert.Single(db.Notifications, n => n.RecipientId == client.Id);
        Assert.Contains("accepté", notification.Message);
    }

    [Fact]
    public async Task AcceptingMixedAquapowerJustificationRestoresTheSecondaryCredit()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db);
        subscription.Plan.SecondaryActivityType = ActivityType.Aquapower;
        subscription.Plan.SecondarySessionCount = 5;
        subscription.SecondarySessionsUsed = 1;
        session.ActivityType = ActivityType.Aquapower;
        await db.SaveChangesAsync();
        await CancelLateAsync(db, client, session, withJustification: true);

        var status = await ServiceFor(db).DecideAsync(
            client.Id, session.Id, accepted: true, CancellationToken.None);

        Assert.Equal(JustificatifDecisionStatus.Decided, status);
        Assert.Equal(0, subscription.SessionsUsed);
        Assert.Equal(0, subscription.SecondarySessionsUsed);
    }

    [Fact]
    public async Task RefusingKeepsTheCreditConsumedAndDeletesTheFile()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db);
        await CancelLateAsync(db, client, session, withJustification: true);

        var status = await ServiceFor(db).DecideAsync(client.Id, session.Id, accepted: false, CancellationToken.None);

        Assert.Equal(JustificatifDecisionStatus.Decided, status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.LateCancelled, (await db.Reservations.SingleAsync()).Status);
        var justificatif = await db.Justificatifs.SingleAsync();
        Assert.False(justificatif.Accepted);
        Assert.Null(justificatif.Proof);
        Assert.Contains("refusé", Assert.Single(db.Notifications, n => n.RecipientId == client.Id).Message);
    }

    [Fact]
    public async Task ADecisionIsFinal()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db);
        await CancelLateAsync(db, client, session, withJustification: true);
        var service = ServiceFor(db);
        await service.DecideAsync(client.Id, session.Id, accepted: false, CancellationToken.None);

        var again = await service.DecideAsync(client.Id, session.Id, accepted: true, CancellationToken.None);

        Assert.Equal(JustificatifDecisionStatus.AlreadyDecided, again);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.False((await db.Justificatifs.SingleAsync()).Accepted);
    }

    [Fact]
    public async Task DecidingAnUnknownJustificatifReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var (client, _, session) = await SeedAsync(db);

        var status = await ServiceFor(db).DecideAsync(client.Id, session.Id, accepted: true, CancellationToken.None);

        Assert.Equal(JustificatifDecisionStatus.NotFound, status);
    }

    [Fact]
    public async Task TheClientCanDeleteTheFileButTheRequestStaysPending()
    {
        await using var db = CreateDatabase();
        var (client, _, session) = await SeedAsync(db);
        await CancelLateAsync(db, client, session, withJustification: true);
        var service = ServiceFor(db);

        Assert.True(await service.DeleteProofAsync(client.Id, session.Id, CancellationToken.None));

        var justificatif = await db.Justificatifs.SingleAsync();
        Assert.Null(justificatif.Proof);
        Assert.Null(justificatif.Accepted);
        Assert.Equal("Certificat médical", justificatif.Comment);
        Assert.Null(await service.GetProofAsync(client.Id, session.Id, CancellationToken.None));
    }

    [Fact]
    public async Task ThePendingListExposesWhetherAFileExistsButNotTheFile()
    {
        await using var db = CreateDatabase();
        var (client, _, session) = await SeedAsync(db);
        await CancelLateAsync(db, client, session, withJustification: true);
        var service = ServiceFor(db);

        var item = Assert.Single(await service.ListAsync(pendingOnly: true, CancellationToken.None));
        Assert.True(item.HasProof);
        Assert.Equal("Camille Client", item.ClientName);

        await service.DecideAsync(client.Id, session.Id, accepted: true, CancellationToken.None);
        Assert.Empty(await service.ListAsync(pendingOnly: true, CancellationToken.None));
        Assert.False(Assert.Single(await service.ListAsync(pendingOnly: false, CancellationToken.None)).HasProof);
    }

    [Fact]
    public async Task BookingAgainAfterALateCancellationRemovesTheJustification()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db);
        await CancelLateAsync(db, client, session, withJustification: true);

        // The same row is reused by a new booking: the old request must not survive it.
        await JustificatifService.RemoveForReservationAsync(db, client.Id, session.Id, CancellationToken.None);
        await db.SaveChangesAsync();

        Assert.Empty(db.Justificatifs);
        Assert.Equal(1, subscription.SessionsUsed);
    }

    [Fact]
    public async Task ALateCancelledOneOffExpiresAndComesBackWhenTheJustificationIsAccepted()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db, validityDuration: 0);
        await CancelLateAsync(db, client, session, withJustification: true);
        Assert.Equal(SubscriptionStatus.Expired, subscription.Status);

        var listed = Assert.Single(await new SubscriptionService(db).GetCurrentAsync(client.Id));
        Assert.Equal(SubscriptionStatus.Expired, listed.Status);

        await ServiceFor(db).DecideAsync(client.Id, session.Id, accepted: true, CancellationToken.None);

        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Equal(0, subscription.SessionsUsed);
    }

    [Fact]
    public async Task ARefusedOneOffStaysExpired()
    {
        await using var db = CreateDatabase();
        var (client, subscription, session) = await SeedAsync(db, validityDuration: 0);
        await CancelLateAsync(db, client, session, withJustification: true);

        await ServiceFor(db).DecideAsync(client.Id, session.Id, accepted: false, CancellationToken.None);

        Assert.Equal(SubscriptionStatus.Expired, subscription.Status);
    }

    [Fact]
    public async Task OnlyAdminsAreNotifiedOfALateCancellation()
    {
        await using var db = CreateDatabase();
        var (client, _, session) = await SeedAsync(db);
        var student = new User { Role = Role.Student, FirstName = "Sam", LastName = "Étudiant" };
        db.Users.Add(student);
        await db.SaveChangesAsync();

        await CancelLateAsync(db, client, session, withJustification: true);

        var admin = await db.Users.SingleAsync(u => u.Role == Role.Admin);
        var notification = Assert.Single(db.Notifications);
        Assert.Equal(admin.Id, notification.RecipientId);
        Assert.Contains("justificatif", notification.Message);
        Assert.DoesNotContain(db.Notifications, n => n.RecipientId == student.Id);
    }

    private static CancellationJustification Justification() =>
        new("Certificat médical", Pdf, "application/pdf");

    private static async Task CancelLateAsync(
        AppDbContext db, User client, Session session, bool withJustification)
    {
        var result = await new SessionService(db, AtBrusselsTime(2026, 12, 9, 20, 0))
            .CancelClientReservationAsync(
                client.Id,
                session.Id,
                confirmAfterDeadline: true,
                CancellationToken.None,
                withJustification ? Justification() : null);
        Assert.Equal(CancelClientReservationStatus.Cancelled, result.Status);
        Assert.False(result.CreditRestored);
    }

    private static JustificatifService ServiceFor(AppDbContext db) =>
        new(db, new SessionService(db), AtBrusselsTime(2026, 12, 11, 9, 0));

    private static async Task<(User Client, Subscription Subscription, Session Session)> SeedAsync(AppDbContext db, int validityDuration = 5)
    {
        var client = new User { Role = Role.Client, FirstName = "Camille", LastName = "Client" };
        var admin = new User { Role = Role.Admin, FirstName = "Valérie", LastName = "Admin" };
        var plan = new SubscriptionPlan
        {
            Name = "Pack",
            ActivityType = ActivityType.Aquabike,
            Price = 100,
            SessionCount = 10,
            ValidityDuration = validityDuration,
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
                DateTime.SpecifyKind(new DateTime(2026, 12, 10, 9, 0, 0), DateTimeKind.Unspecified),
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

        return (client, subscription, session);
    }

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static TimeProvider AtBrusselsTime(int year, int month, int day, int hour, int minute)
    {
        var local = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        return new FixedTimeProvider(new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, Brussels)));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
