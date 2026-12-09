using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace backend.Tests;

public sealed class SessionGeneratorTests
{
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    [Fact]
    public async Task ProposalStartsTheMondayAfterTheLastSessionAndCoversWholeWeeks()
    {
        await using var db = CreateDatabase();
        var saturday = SessionGenerator.TodayInBrussels().AddDays(7);
        while (saturday.DayOfWeek != DayOfWeek.Saturday)
        {
            saturday = saturday.AddDays(1);
        }

        db.Sessions.Add(new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = TimeZoneInfo.ConvertTimeToUtc(
                saturday.ToDateTime(new TimeOnly(10, 30), DateTimeKind.Unspecified), Brussels)
        });
        await db.SaveChangesAsync();

        var proposal = await new SessionGenerator(db, NullLogger<SessionGenerator>.Instance)
            .ProposeAsync(4, CancellationToken.None);

        Assert.Equal(saturday.AddDays(2), proposal.From);
        Assert.Equal(DayOfWeek.Monday, proposal.From.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, proposal.To.DayOfWeek);
        Assert.Equal(4 * 7 - 1, proposal.To.DayNumber - proposal.From.DayNumber);
    }

    [Fact]
    public async Task AnActivityClosureOnlyRemovesTheSlotsOfThatActivity()
    {
        await using var db = CreateDatabase();
        var today = SessionGenerator.TodayInBrussels();
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            db.TimeSlots.Add(new TimeSlot { ActivityType = ActivityType.Aquabike, DayOfWeek = day, StartTime = new TimeOnly(18, 30) });
            db.TimeSlots.Add(new TimeSlot { ActivityType = ActivityType.Aquagym, DayOfWeek = day, StartTime = new TimeOnly(10, 0) });
        }

        db.Closures.Add(new Closure
        {
            StartDate = today, EndDate = today.AddDays(60), Reason = "Bassin", ActivityType = ActivityType.Aquabike
        });
        await db.SaveChangesAsync();

        var proposal = await new SessionGenerator(db, NullLogger<SessionGenerator>.Instance)
            .ProposeAsync(2, CancellationToken.None);

        Assert.NotEmpty(proposal.Sessions);
        Assert.All(proposal.Sessions, s => Assert.Equal(ActivityType.Aquagym, s.ActivityType));
        Assert.Equal(ActivityType.Aquabike, Assert.Single(proposal.Closures).ActivityType);
    }

    private static AppDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }
}
