using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace backend.Tests;

public sealed class PlanningCoverageTests
{
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");
    private static readonly DateOnly Today = new(2027, 1, 15);
    private static readonly DateOnly Required = Today.AddMonths(BookingService.MaxMonthsAhead);

    [Fact]
    public async Task APlanningReachingTheBookingHorizonIsSufficient()
    {
        await using var db = CreateDatabase();
        await AddSessionAsync(db, Required);

        var coverage = await ServiceAt(db, Today, 8).GetCoverageAsync(default);

        Assert.Equal(Required, coverage.CoveredUntil);
        Assert.Equal(Required, coverage.RequiredUntil);
        Assert.True(coverage.IsSufficient);
    }

    [Fact]
    public async Task APlanningEndingBeforeTheBookingHorizonIsInsufficient()
    {
        await using var db = CreateDatabase();
        await AddSessionAsync(db, Today.AddDays(10));
        await AddSessionAsync(db, Required.AddDays(-1));

        var coverage = await ServiceAt(db, Today, 8).GetCoverageAsync(default);

        Assert.Equal(Required.AddDays(-1), coverage.CoveredUntil);
        Assert.False(coverage.IsSufficient);
    }

    [Fact]
    public async Task WithoutAnySessionThePlanningIsInsufficient()
    {
        await using var db = CreateDatabase();

        var coverage = await ServiceAt(db, Today, 8).GetCoverageAsync(default);

        Assert.Null(coverage.CoveredUntil);
        Assert.False(coverage.IsSufficient);
    }

    [Fact]
    public async Task ACancelledSessionCountsInTheCoverage()
    {
        await using var db = CreateDatabase();
        await AddSessionAsync(db, Required, SessionStatus.Cancelled);

        var coverage = await ServiceAt(db, Today, 8).GetCoverageAsync(default);

        Assert.True(coverage.IsSufficient);
    }

    [Fact]
    public async Task AdminsAreRemindedEveryMorningWhileThePlanningIsInsufficientButOnlyOncePerDay()
    {
        await using var db = CreateDatabase();
        var (admin, student) = await AddStaffAsync(db);
        await AddSessionAsync(db, Today.AddDays(20));

        var first = await ServiceAt(db, Today, 8).NotifyAdminsIfInsufficientAsync(default);
        var sameDay = await ServiceAt(db, Today, 15).NotifyAdminsIfInsufficientAsync(default);
        var nextDay = await ServiceAt(db, Today.AddDays(1), 8).NotifyAdminsIfInsufficientAsync(default);

        Assert.True(first);
        Assert.False(sameDay);
        Assert.True(nextDay);
        var reminders = db.Notifications.Where(n => n.RecipientId == admin.Id).ToList();
        Assert.Equal(2, reminders.Count);
        Assert.All(reminders, n => Assert.Equal(
            $"Le planning est généré jusqu’au {Today.AddDays(20):dd'/'MM'/'yyyy}. Générez la suite pour que les clients puissent réserver jusqu’à 3 mois à l’avance.",
            n.Message));
        Assert.DoesNotContain(db.Notifications, n => n.RecipientId == student.Id);
    }

    [Fact]
    public async Task AdminsAreToldWhenNoSessionIsGenerated()
    {
        await using var db = CreateDatabase();
        var (admin, _) = await AddStaffAsync(db);

        await ServiceAt(db, Today, 8).NotifyAdminsIfInsufficientAsync(default);

        Assert.StartsWith("Aucune séance n’est générée.", db.Notifications.Single(n => n.RecipientId == admin.Id).Message);
    }

    [Fact]
    public async Task NoReminderIsSentWhenThePlanningIsSufficient()
    {
        await using var db = CreateDatabase();
        await AddStaffAsync(db);
        await AddSessionAsync(db, Required.AddDays(3));

        var sent = await ServiceAt(db, Today, 8).NotifyAdminsIfInsufficientAsync(default);

        Assert.False(sent);
        Assert.Empty(db.Notifications);
    }

    [Theory]
    [InlineData(7, 59, 0)]
    [InlineData(8, 0, 1)]
    [InlineData(18, 30, 1)]
    public void TheNextCheckIsAt8InTheMorning(int hour, int minute, int daysLater)
    {
        var now = new DateTime(2027, 1, 15, hour, minute, 0);

        Assert.Equal(new DateTime(2027, 1, 15 + daysLater, 8, 0, 0), PlanningReminderWorker.NextCheck(now));
    }

    private static async Task<(User Admin, User Student)> AddStaffAsync(AppDbContext db)
    {
        var admin = new User { Role = Role.Admin, FirstName = "Ada", LastName = "Admin", Email = "ada@example.com" };
        var student = new User { Role = Role.Student, FirstName = "Sam", LastName = "Student", Email = "sam@example.com" };
        db.Users.AddRange(admin, student);
        await db.SaveChangesAsync();
        return (admin, student);
    }

    private static async Task AddSessionAsync(
        AppDbContext db, DateOnly date, SessionStatus status = SessionStatus.Scheduled)
    {
        db.Sessions.Add(new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = ToUtc(date, 18),
            Status = status
        });
        await db.SaveChangesAsync();
    }

    private static DateTime ToUtc(DateOnly date, int hour) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(hour, 0)), Brussels);

    private static PlanningCoverageService ServiceAt(AppDbContext db, DateOnly date, int hour) =>
        new(db, new FixedTimeProvider(new DateTimeOffset(ToUtc(date, hour))));

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
