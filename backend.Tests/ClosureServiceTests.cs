using backend.Contracts.Closures;
using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

public sealed class ClosureServiceTests
{
    private static readonly DateOnly Today = SessionGenerator.TodayInBrussels();
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    [Fact]
    public async Task CreatingAClosureCancelsRefundsAndNotifiesTheSessionsOfThePeriod()
    {
        await using var db = CreateDatabase();
        var subscription = await AddSubscriptionAsync(db, sessionsUsed: 2);
        var inside = await AddSessionAsync(db, Today.AddDays(11));
        var outside = await AddSessionAsync(db, Today.AddDays(20));
        await AddReservationAsync(db, inside, subscription);

        var result = await CreateService(db).CreateAsync(
            new CreateClosuresRequest(Today.AddDays(10), Today.AddDays(12), "Vacances"), CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Saved, result.Status);
        Assert.Equal(1, result.CancelledSessions);
        Assert.Equal(1, result.NotifiedClients);
        Assert.Equal(SessionStatus.Cancelled, inside.Status);
        Assert.Equal("Fermeture : Vacances", inside.CancellationReason);
        Assert.Equal(SessionStatus.Scheduled, outside.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Equal(ReservationStatus.Cancelled, (await db.Reservations.SingleAsync()).Status);
        Assert.Single(db.Notifications);
        Assert.Single(db.Closures);
    }

    [Fact]
    public async Task ImpactCountsScheduledSessionsAndTheirActiveReservations()
    {
        await using var db = CreateDatabase();
        var subscription = await AddSubscriptionAsync(db, sessionsUsed: 1);
        var session = await AddSessionAsync(db, Today.AddDays(11));
        await AddSessionAsync(db, Today.AddDays(11), SessionStatus.Cancelled);
        await AddReservationAsync(db, session, subscription);

        var impact = await CreateService(db).GetImpactAsync(
            Today.AddDays(10), Today.AddDays(12), null, CancellationToken.None);

        Assert.Equal(1, impact.Sessions);
        Assert.Equal(1, impact.Clients);
    }

    [Fact]
    public async Task OverlappingAnotherClosureIsAConflictThatNamesIt()
    {
        await using var db = CreateDatabase();
        db.Closures.Add(new Closure { StartDate = Today.AddDays(10), EndDate = Today.AddDays(15), Reason = "Noël" });
        await db.SaveChangesAsync();

        var result = await CreateService(db).CreateAsync(
            new CreateClosuresRequest(Today.AddDays(14), Today.AddDays(20), "Travaux"), CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Conflict, result.Status);
        Assert.Contains("Noël", result.Error);
        Assert.Single(db.Closures);
    }

    [Fact]
    public async Task AClosureCannotEndInThePastNorStartAfterItsEnd()
    {
        await using var db = CreateDatabase();
        var service = CreateService(db);

        var past = await service.CreateAsync(
            new CreateClosuresRequest(Today.AddDays(-5), Today.AddDays(-1), "Passé"), CancellationToken.None);
        var reversed = await service.CreateAsync(
            new CreateClosuresRequest(Today.AddDays(5), Today.AddDays(4), "Inversé"), CancellationToken.None);
        var noReason = await service.CreateAsync(
            new CreateClosuresRequest(Today.AddDays(5), Today.AddDays(6), "  "), CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Invalid, past.Status);
        Assert.Equal(SaveClosureStatus.Invalid, reversed.Status);
        Assert.Equal(SaveClosureStatus.Invalid, noReason.Status);
        Assert.Empty(db.Closures);
    }

    [Fact]
    public async Task ShorteningOrDeletingAClosureDoesNotReopenCancelledSessions()
    {
        await using var db = CreateDatabase();
        var session = await AddSessionAsync(db, Today.AddDays(12));
        var service = CreateService(db);
        var created = await service.CreateAsync(
            new CreateClosuresRequest(Today.AddDays(10), Today.AddDays(12), "Vacances"), CancellationToken.None);
        var id = created.Closures![0].Id;

        var shortened = await service.UpdateAsync(
            id, new ClosureRequest(Today.AddDays(10), Today.AddDays(11), "Vacances"), CancellationToken.None);
        Assert.Equal(SaveClosureStatus.Saved, shortened.Status);
        Assert.Equal(SessionStatus.Cancelled, session.Status);

        Assert.True(await service.DeleteAsync(id, CancellationToken.None));
        Assert.Equal(SessionStatus.Cancelled, session.Status);
        Assert.Empty(db.Closures);
    }

    [Fact]
    public async Task ChoosingTheThreeActivitiesCreatesOneClosureForTheWholeCentre()
    {
        await using var db = CreateDatabase();

        var result = await CreateService(db).CreateAsync(
            new CreateClosuresRequest(
                Today.AddDays(10), Today.AddDays(12), "Vidange",
                [ActivityType.Aquabike, ActivityType.Aquagym, ActivityType.Aquapower]),
            CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Saved, result.Status);
        var closure = Assert.Single(db.Closures);
        Assert.Null(closure.ActivityType);
    }

    [Fact]
    public async Task ChoosingTwoActivitiesCreatesOneClosurePerActivity()
    {
        await using var db = CreateDatabase();

        var result = await CreateService(db).CreateAsync(
            new CreateClosuresRequest(
                Today.AddDays(10), Today.AddDays(12), "Travaux",
                [ActivityType.Aquagym, ActivityType.Aquabike]),
            CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Saved, result.Status);
        Assert.Equal(2, result.Closures!.Count);
        Assert.Equal(
            [ActivityType.Aquabike, ActivityType.Aquagym],
            db.Closures.Select(c => c.ActivityType!.Value).OrderBy(a => a).ToList());
        Assert.All(db.Closures, c => Assert.Equal("Travaux", c.Reason));
    }

    [Theory]
    [InlineData(ActivityType.Aquabike, ActivityType.Aquabike, true)]
    [InlineData(ActivityType.Aquabike, ActivityType.Aquagym, false)]
    [InlineData(null, ActivityType.Aquagym, true)]
    [InlineData(ActivityType.Aquagym, null, true)]
    public async Task OverlappingClosuresConflictOnlyForTheSameActivityOrTheWholeCentre(
        ActivityType? existing, ActivityType? requested, bool conflict)
    {
        await using var db = CreateDatabase();
        db.Closures.Add(new Closure
        {
            StartDate = Today.AddDays(10), EndDate = Today.AddDays(15), Reason = "Noël", ActivityType = existing
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).CreateAsync(
            new CreateClosuresRequest(
                Today.AddDays(14), Today.AddDays(20), "Travaux",
                requested is { } activity ? [activity] : null),
            CancellationToken.None);

        Assert.Equal(conflict ? SaveClosureStatus.Conflict : SaveClosureStatus.Saved, result.Status);
        Assert.Equal(conflict ? 1 : 2, await db.Closures.CountAsync());
    }

    [Fact]
    public async Task ConflictWithAWholeCentreClosureSaysSo()
    {
        await using var db = CreateDatabase();
        db.Closures.Add(new Closure { StartDate = Today.AddDays(10), EndDate = Today.AddDays(15), Reason = "Noël" });
        await db.SaveChangesAsync();

        var result = await CreateService(db).CreateAsync(
            new CreateClosuresRequest(Today.AddDays(14), Today.AddDays(20), "Travaux", [ActivityType.Aquagym]),
            CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Conflict, result.Status);
        Assert.Contains("chevauche une fermeture de tout le centre", result.Error);
    }

    [Fact]
    public async Task ConflictWithTheSameActivityNamesTheActivityRule()
    {
        await using var db = CreateDatabase();
        db.Closures.Add(new Closure
        {
            StartDate = Today.AddDays(10), EndDate = Today.AddDays(15), Reason = "Noël", ActivityType = ActivityType.Aquabike
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).CreateAsync(
            new CreateClosuresRequest(Today.AddDays(14), Today.AddDays(20), "Travaux", [ActivityType.Aquabike]),
            CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Conflict, result.Status);
        Assert.Contains("chevauche une fermeture existante pour cette activité", result.Error);
        Assert.Contains("Noël", result.Error);
    }

    [Fact]
    public async Task UpdatingAClosureToTheWholeCentreConflictsWithAnActivityClosure()
    {
        await using var db = CreateDatabase();
        var service = CreateService(db);
        await service.CreateAsync(
            new CreateClosuresRequest(Today.AddDays(10), Today.AddDays(12), "Bassin", [ActivityType.Aquabike]),
            CancellationToken.None);
        var aquagym = await service.CreateAsync(
            new CreateClosuresRequest(Today.AddDays(10), Today.AddDays(12), "Bassin", [ActivityType.Aquagym]),
            CancellationToken.None);

        var result = await service.UpdateAsync(
            aquagym.Closures![0].Id,
            new ClosureRequest(Today.AddDays(10), Today.AddDays(12), "Bassin", null),
            CancellationToken.None);

        Assert.Equal(SaveClosureStatus.Conflict, result.Status);
        Assert.Contains("Créez plutôt une fermeture par activité", result.Error);
    }

    [Fact]
    public async Task AnActivityClosureOnlyCancelsAndCountsTheSessionsOfThatActivity()
    {
        await using var db = CreateDatabase();
        var aquabike = await AddSessionAsync(db, Today.AddDays(11));
        var aquagym = await AddSessionAsync(db, Today.AddDays(11), activity: ActivityType.Aquagym, hour: 10);
        var service = CreateService(db);

        var impact = await service.GetImpactAsync(
            Today.AddDays(10), Today.AddDays(12), [ActivityType.Aquabike], CancellationToken.None);
        var result = await service.CreateAsync(
            new CreateClosuresRequest(Today.AddDays(10), Today.AddDays(12), "Bassin", [ActivityType.Aquabike]),
            CancellationToken.None);

        Assert.Equal(1, impact.Sessions);
        Assert.Equal(1, result.CancelledSessions);
        Assert.Equal(SessionStatus.Cancelled, aquabike.Status);
        Assert.Equal(SessionStatus.Scheduled, aquagym.Status);
    }

    [Fact]
    public async Task AnActivityClosureOnlyExtendsTheSubscriptionsOfThatActivity()
    {
        await using var db = CreateDatabase();
        var aquabike = await AddSubscriptionAsync(db, sessionsUsed: 0);
        var aquagym = await AddSubscriptionAsync(db, sessionsUsed: 0, ActivityType.Aquagym);

        await CreateService(db).CreateAsync(
            new CreateClosuresRequest(Today.AddDays(10), Today.AddDays(12), "Bassin", [ActivityType.Aquabike]),
            CancellationToken.None);

        Assert.Equal(3, aquabike.ClosureDays);
        Assert.Equal(Today.AddDays(38), aquabike.EndDate);
        Assert.Equal(0, aquagym.ClosureDays);
        Assert.Equal(Today.AddDays(35), aquagym.EndDate);
    }

    [Fact]
    public async Task DeletingAnActivityClosureOnlyShortensTheSubscriptionsOfThatActivity()
    {
        await using var db = CreateDatabase();
        var aquabike = await AddSubscriptionAsync(db, sessionsUsed: 0);
        var aquagym = await AddSubscriptionAsync(db, sessionsUsed: 0, ActivityType.Aquagym);
        var service = CreateService(db);
        var created = await service.CreateAsync(
            new CreateClosuresRequest(
                Today.AddDays(10), Today.AddDays(12), "Bassin", [ActivityType.Aquabike, ActivityType.Aquagym]),
            CancellationToken.None);
        var aquabikeClosure = created.Closures!.Single(c => c.ActivityType == ActivityType.Aquabike);

        Assert.True(await service.DeleteAsync(aquabikeClosure.Id, CancellationToken.None));

        Assert.Equal(0, aquabike.ClosureDays);
        Assert.Equal(Today.AddDays(35), aquabike.EndDate);
        Assert.Equal(3, aquagym.ClosureDays);
        Assert.Equal(Today.AddDays(38), aquagym.EndDate);
    }

    private static ClosureService CreateService(AppDbContext db) => new(db, new SessionService(db));

    private static AppDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings =>
                warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<Session> AddSessionAsync(
        AppDbContext db,
        DateOnly date,
        SessionStatus status = SessionStatus.Scheduled,
        ActivityType activity = ActivityType.Aquabike,
        int hour = 18)
    {
        var session = new Session
        {
            ActivityType = activity,
            StartsAt = TimeZoneInfo.ConvertTimeToUtc(
                date.ToDateTime(new TimeOnly(hour, 30), DateTimeKind.Unspecified), Brussels),
            Status = status
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    private static async Task<Subscription> AddSubscriptionAsync(
        AppDbContext db, int sessionsUsed, ActivityType activity = ActivityType.Aquabike)
    {
        var client = new User
        {
            Role = Role.Client,
            FirstName = "Camille",
            LastName = "Dupont",
            Email = $"camille.{activity}@example.com".ToLowerInvariant()
        };
        var plan = new SubscriptionPlan
        {
            ActivityType = activity,
            Name = "10 séances - 5 semaines",
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 5,
            DurationUnit = DurationUnit.Week
        };
        var subscription = new Subscription
        {
            Client = client,
            Plan = plan,
            PricePaid = plan.Price,
            StartDate = Today,
            EndDate = Today.AddDays(35),
            SessionsUsed = sessionsUsed,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return subscription;
    }

    private static async Task AddReservationAsync(AppDbContext db, Session session, Subscription subscription)
    {
        db.Reservations.Add(new Reservation
        {
            ClientId = subscription.ClientId,
            SessionId = session.Id,
            SubscriptionId = subscription.Id
        });
        await db.SaveChangesAsync();
    }
}
