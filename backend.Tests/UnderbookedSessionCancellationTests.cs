using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class UnderbookedSessionCancellationTests
{
    private static readonly TimeZoneInfo Brussels =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    // The refund and the extension read the real date, so the sessions stay in the future.
    private static readonly DateOnly Today = SessionGenerator.TodayInBrussels();
    private static readonly DateOnly SessionDay = Today.AddDays(10);

    [Fact]
    public async Task SixRegisteredClientsGetTheSessionBackAWeekMoreAndANotification()
    {
        await using var db = CreateDatabase();
        var (session, subscriptions, admin) = await SeedAsync(db, registered: 6);
        var endDate = subscriptions[0].EndDate!.Value;

        var cancelled = await ServiceAt(db, SessionDay, 13).CancelIfUnderbookedAsync(
            session.Id, CancellationToken.None);

        Assert.True(cancelled);
        Assert.Equal(SessionStatus.Cancelled, session.Status);
        Assert.Contains("insuffisant", session.CancellationReason);
        Assert.All(db.Reservations, r => Assert.Equal(ReservationStatus.Cancelled, r.Status));
        Assert.All(subscriptions, s =>
        {
            Assert.Equal(0, s.SessionsUsed);
            Assert.Equal(endDate.AddDays(7), s.EndDate);
        });
        Assert.Equal(6, db.Notifications.Count(n => n.RecipientId != admin.Id));
        Assert.Contains("prolongé", db.Notifications.First(n => n.RecipientId != admin.Id).Message);
        Assert.Contains("6 inscrit(s)", db.Notifications.Single(n => n.RecipientId == admin.Id).Message);
    }

    [Fact]
    public async Task CancellationAsksActiveStudentsToCallClientsWithoutEmail()
    {
        await using var db = CreateDatabase();
        var (session, subscriptions, _) = await SeedAsync(db, registered: 2);
        var phoneOnly = subscriptions[0].Client;
        phoneOnly.PhoneNumber = "+32 470 12 34 56";
        subscriptions[1].Client.Email = "client@example.com";
        subscriptions[1].Client.PhoneNumber = "+32 470 98 76 54";
        var student = new User { Role = Role.Student, FirstName = "Étudiant", LastName = "Actif" };
        var inactiveStudent = new User
        {
            Role = Role.Student, FirstName = "Étudiant", LastName = "Inactif", IsActive = false
        };
        db.Users.AddRange(student, inactiveStudent);
        await db.SaveChangesAsync();

        Assert.True(await ServiceAt(db, SessionDay, 13).CancelIfUnderbookedAsync(session.Id, default));

        var reminder = Assert.Single(db.Notifications
            .Where(n => n.Message.StartsWith("À appeler") || n.Message.StartsWith("Client à appeler")));
        Assert.Equal(student.Id, reminder.RecipientId);
        Assert.Contains(phoneOnly.PhoneNumber, reminder.Message);
        Assert.Contains("est annulée", reminder.Message);
        Assert.Equal(2, db.Notifications.Count(n => subscriptions.Select(s => s.ClientId).Contains(n.RecipientId)));
    }

    [Fact]
    public async Task SevenRegisteredClientsKeepTheSession()
    {
        await using var db = CreateDatabase();
        var (session, subscriptions, _) = await SeedAsync(db, registered: 7);

        var cancelled = await ServiceAt(db, SessionDay, 13).CancelIfUnderbookedAsync(
            session.Id, CancellationToken.None);

        Assert.False(cancelled);
        Assert.Equal(SessionStatus.Scheduled, session.Status);
        Assert.All(subscriptions, s => Assert.Equal(1, s.SessionsUsed));
        Assert.Empty(db.Notifications);
    }

    [Fact]
    public async Task AStartedSessionIsLeftAlone()
    {
        await using var db = CreateDatabase();
        var (session, _, _) = await SeedAsync(db, registered: 1);

        var cancelled = await ServiceAt(db, SessionDay, 19).CancelIfUnderbookedAsync(
            session.Id, CancellationToken.None);

        Assert.False(cancelled);
        Assert.Equal(SessionStatus.Scheduled, session.Status);
    }

    [Fact]
    public async Task EachCheckTimeSelectsItsOwnSessions()
    {
        await using var db = CreateDatabase();
        var morning = SessionAt(SessionDay, 9, 0);
        var earlyAfternoon = SessionAt(SessionDay, 13, 45);
        var evening = SessionAt(SessionDay, 17, 0);
        var cancelled = SessionAt(SessionDay, 18, 0);
        cancelled.Status = SessionStatus.Cancelled;
        var nextEvening = SessionAt(SessionDay.AddDays(1), 18, 0);
        db.Sessions.AddRange(morning, earlyAfternoon, evening, cancelled, nextEvening);
        await db.SaveChangesAsync();
        var service = new SessionService(db);

        var atThirteen = await service.GetSessionsToCheckAsync(
            SessionDay.ToDateTime(new TimeOnly(13, 0)), CancellationToken.None);
        var theEveningBefore = await service.GetSessionsToCheckAsync(
            SessionDay.AddDays(-1).ToDateTime(new TimeOnly(20, 0)), CancellationToken.None);

        Assert.Equal([evening.Id], atThirteen);
        Assert.Equal([morning.Id, earlyAfternoon.Id], theEveningBefore);
    }

    [Theory]
    [InlineData("2026-12-10T08:00", "2026-12-10T13:00")]
    [InlineData("2026-12-10T13:00", "2026-12-10T20:00")]
    [InlineData("2026-12-10T19:59", "2026-12-10T20:00")]
    [InlineData("2026-12-10T20:00", "2026-12-11T13:00")]
    public void TheNextCheckIsAtThirteenOrTwentyHours(string now, string expected) =>
        Assert.Equal(DateTime.Parse(expected), UnderbookedSessionWorker.NextCheck(DateTime.Parse(now)));

    [Theory]
    [InlineData(false)] // the client cancels late: the session credit is lost
    [InlineData(true)] // the admin removes the client: the session credit is given back
    public async Task AKeptSessionStaysOpenWhenAClientLeavesAfterTheCheck(bool removedByAdmin)
    {
        await using var db = CreateDatabase();
        var (session, subscriptions, _) = await SeedAsync(db, registered: 7);
        var leaving = subscriptions[0];
        var newcomer = new Subscription
        {
            Client = new User { Role = Role.Client, FirstName = "Nouveau", LastName = "Client" },
            Plan = leaving.Plan,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online,
            StartDate = leaving.StartDate,
            EndDate = leaving.EndDate
        };
        db.Subscriptions.Add(newcomer);
        await db.SaveChangesAsync();
        var service = ServiceAt(db, SessionDay, 14);

        Assert.False(await ServiceAt(db, SessionDay, 13).CancelIfUnderbookedAsync(session.Id, default));

        if (removedByAdmin)
        {
            var removal = await service.RemoveClientFromSessionAsync(session.Id, leaving.ClientId, default);
            Assert.Equal(RemoveClientFromSessionStatus.Removed, removal.Status);
        }
        else
        {
            var late = await service.CancelClientReservationAsync(
                leaving.ClientId, session.Id, confirmAfterDeadline: true, default);
            Assert.Equal(CancelClientReservationStatus.Cancelled, late.Status);
        }

        Assert.Equal(SessionStatus.Scheduled, session.Status);
        Assert.Equal(removedByAdmin ? 0 : 1, leaving.SessionsUsed);
        Assert.Equal(6, db.Reservations.Count(r => r.Status != ReservationStatus.Cancelled && r.Status != ReservationStatus.LateCancelled));

        var booking = await new BookingService(db, service)
            .BookAsync(newcomer.ClientId, session.Id, subscriptionId: null, default);

        Assert.Null(booking.Failure);
        Assert.Equal(1, newcomer.SessionsUsed);
        Assert.Equal(SessionStatus.Scheduled, session.Status);
        Assert.Equal(7, db.Reservations.Count(r => r.Status != ReservationStatus.Cancelled && r.Status != ReservationStatus.LateCancelled));
    }

    private static async Task<(Session Session, List<Subscription> Subscriptions, User Admin)> SeedAsync(
        AppDbContext db,
        int registered)
    {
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
        var session = SessionAt(SessionDay, 18, 30);
        db.Users.Add(admin);
        db.SubscriptionPlans.Add(plan);
        db.Sessions.Add(session);

        var startDate = Today.AddDays(-7);
        var subscriptions = new List<Subscription>();
        for (var i = 0; i < registered; i++)
        {
            var subscription = new Subscription
            {
                Client = new User { Role = Role.Client, FirstName = $"Client{i}", LastName = "Test" },
                Plan = plan,
                SessionsUsed = 1,
                Status = SubscriptionStatus.Active,
                PaymentMethod = PaymentMethod.Online,
                StartDate = startDate,
                EndDate = SubscriptionPeriod.ComputeEndDate(plan, startDate)
            };
            subscriptions.Add(subscription);
            db.Reservations.Add(new Reservation
            {
                Client = subscription.Client,
                Session = session,
                Subscription = subscription
            });
        }

        await db.SaveChangesAsync();
        return (session, subscriptions, admin);
    }

    private static Session SessionAt(DateOnly date, int hour, int minute) =>
        new()
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = ToUtc(date, hour, minute)
        };

    private static DateTime ToUtc(DateOnly date, int hour, int minute) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(hour, minute)), Brussels);

    private static SessionService ServiceAt(AppDbContext db, DateOnly date, int hour) =>
        new(db, new FixedTimeProvider(new DateTimeOffset(ToUtc(date, hour, 0))));

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
