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

    private static AppDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }
}
