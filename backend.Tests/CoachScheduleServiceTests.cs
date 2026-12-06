using backend.Data;
using backend.Contracts.ScheduledSessions;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace backend.Tests;

public sealed class CoachScheduleServiceTests
{
    [Fact]
    public async Task CoachScheduleContainsOnlyAssignedSessionsAndCountsNonCancelledReservations()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        var coachedSession = new Session
        {
            ActivityType = ActivityType.Aquagym,
            StartsAt = DateTime.UtcNow.AddDays(1),
            MaxParticipants = 8,
            CoachId = 12
        };
        var cancelledSession = new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = DateTime.UtcNow.AddDays(2),
            MaxParticipants = 10,
            Status = SessionStatus.Cancelled,
            CoachId = 12
        };
        db.Sessions.AddRange(coachedSession, cancelledSession, new Session
        {
            ActivityType = ActivityType.Aquapower,
            StartsAt = DateTime.UtcNow.AddDays(3),
            CoachId = 99
        });
        await db.SaveChangesAsync();

        db.Reservations.AddRange(
            ReservationFor(coachedSession, 1, ReservationStatus.Confirmed),
            ReservationFor(coachedSession, 2, ReservationStatus.Present),
            ReservationFor(coachedSession, 3, ReservationStatus.Absent),
            ReservationFor(coachedSession, 4, ReservationStatus.Cancelled),
            ReservationFor(cancelledSession, 5, ReservationStatus.Confirmed));
        await db.SaveChangesAsync();

        var schedule = await new SessionService(db)
            .GetCoachScheduleAsync(12, CancellationToken.None);

        Assert.Collection(
            schedule,
            session =>
            {
                Assert.Equal(coachedSession.Id, session.Id);
                Assert.Equal(ActivityType.Aquagym, session.ActivityType);
                Assert.Equal(coachedSession.StartsAt, session.StartsAt);
                Assert.Equal(SessionStatus.Scheduled, session.Status);
                Assert.Equal(8, session.MaxParticipants);
                Assert.Equal(3, session.RegisteredCount);
            },
            session =>
            {
                Assert.Equal(cancelledSession.Id, session.Id);
                Assert.Equal(SessionStatus.Cancelled, session.Status);
                Assert.Equal(1, session.RegisteredCount);
            });
        Assert.Equal(
            new[] { "Id", "ActivityType", "StartsAt", "Status", "MaxParticipants", "RegisteredCount" },
            typeof(CoachScheduleSessionResponse).GetProperties().Select(property => property.Name));
    }

    private static Reservation ReservationFor(
        Session session,
        int clientId,
        ReservationStatus status) =>
        new()
        {
            ClientId = clientId,
            SessionId = session.Id,
            Session = session,
            SubscriptionId = clientId,
            Status = status
        };
}
