using System.Globalization;
using backend.Contracts.Planning;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public sealed class SessionGenerator(AppDbContext db, ILogger<SessionGenerator> logger)
{
    // Time slots are in Belgian local time, sessions are stored in UTC.
    // The conversion handles summer/winter time (18:30 stays 18:30 all year).
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-BE");
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(Session.DurationMinutes);

    /// <summary>
    /// Propose le planning des <paramref name="weeks"/> semaines qui suivent la dernière séance existante
    /// (ou à partir d'aujourd'hui), sans rien enregistrer.
    /// </summary>
    public async Task<PlanningProposalResponse> ProposeAsync(int weeks, CancellationToken cancellationToken = default)
    {
        var from = await NextStartAsync(cancellationToken);
        var to = from.AddDays(weeks * 7 - 1);
        var closures = (await LoadClosuresAsync(from, to, cancellationToken))
            .OrderBy(c => c.StartDate)
            .Select(c => new PlanningClosure(c.StartDate, c.EndDate, c.Reason))
            .ToList();

        return new PlanningProposalResponse(from, to, closures, await BuildAsync(from, to, cancellationToken));
    }

    /// Creates one session per time slot for each day between from and to (inclusive).
    /// Sessions that already exist are skipped, so it can safely be called several times.
    public async Task<int> GenerateAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var sessions = await BuildAsync(from, to, cancellationToken);
        var defaultCoaches = await LoadDefaultCoachesAsync(cancellationToken);

        db.Sessions.AddRange(sessions.Select(s => ToSession(s, defaultCoaches)));
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("{Count} séances générées du {From} au {To}.", sessions.Count, from, to);
        return sessions.Count;
    }

    /// <summary>
    /// Revalide puis enregistre le planning confirmé : tout dans [from, to], rien dans le passé,
    /// rien pendant une fermeture, au moins une place, aucun chevauchement entre les séances ni avec celles déjà en base.
    /// </summary>
    public async Task<SavePlanningResult> SaveAsync(
        DateOnly from,
        DateOnly to,
        IReadOnlyList<PlannedSession> sessions,
        CancellationToken cancellationToken = default)
    {
        if (sessions.Count == 0)
        {
            return new SavePlanningResult(Error: "Aucune séance à enregistrer.");
        }

        if (to < from)
        {
            return new SavePlanningResult(Error: "La fin de la période précède son début.");
        }

        var nextStart = await NextStartAsync(cancellationToken);
        if (from < nextStart)
        {
            return new SavePlanningResult(
                Error: $"Le planning a changé depuis la proposition : il doit maintenant commencer le {nextStart.ToString("d MMMM yyyy", French)}. Recommencez la génération.",
                IsConflict: true);
        }

        var planned = sessions
            .Select(s => s with { StartsAt = AsUtc(s.StartsAt) })
            .OrderBy(s => s.StartsAt)
            .ToList();

        var now = DateTime.UtcNow;
        var defaultCoaches = await LoadDefaultCoachesAsync(cancellationToken);
        var closures = await LoadClosuresAsync(
            ToBrusselsDate(planned[0].StartsAt), ToBrusselsDate(planned[^1].StartsAt), cancellationToken);

        foreach (var session in planned)
        {
            if (!Enum.IsDefined(session.ActivityType))
            {
                return new SavePlanningResult(Error: $"La séance du {Moment(session.StartsAt)} a une activité inconnue.");
            }

            if (session.MaxParticipants < 1)
            {
                return new SavePlanningResult(Error: $"La séance {Describe(session)} doit avoir au moins une place.");
            }

            if (session.StartsAt <= now)
            {
                return new SavePlanningResult(Error: $"La séance {Describe(session)} est dans le passé.");
            }

            var date = ToBrusselsDate(session.StartsAt);
            if (date < from || date > to)
            {
                return new SavePlanningResult(
                    Error: $"La séance {Describe(session)} est hors de la période du {from.ToString("d MMMM", French)} au {to.ToString("d MMMM yyyy", French)}.");
            }

            if (session.TimeSlotId is { } slotId && !defaultCoaches.ContainsKey(slotId))
            {
                return new SavePlanningResult(Error: $"La séance {Describe(session)} renvoie à un créneau qui n’existe plus.");
            }

            if (FindClosure(date, closures) is { } closure)
            {
                var reason = closure.Reason is null ? "" : $" ({closure.Reason})";
                return new SavePlanningResult(Error: $"La séance {Describe(session)} tombe pendant une fermeture{reason}.");
            }
        }

        for (var i = 1; i < planned.Count; i++)
        {
            if (planned[i].StartsAt - planned[i - 1].StartsAt < Duration)
            {
                return new SavePlanningResult(
                    Error: $"La séance {Describe(planned[i])} chevauche la séance {Describe(planned[i - 1])}.",
                    IsConflict: true);
            }
        }

        var windowStart = planned[0].StartsAt - Duration;
        var windowEnd = planned[^1].StartsAt + Duration;
        var existing = await db.Sessions
            .AsNoTracking()
            .Where(s => s.Status != SessionStatus.Cancelled && s.StartsAt > windowStart && s.StartsAt < windowEnd)
            .Select(s => new PlannedSession(s.ActivityType, s.StartsAt, s.MaxParticipants, s.TimeSlotId))
            .ToListAsync(cancellationToken);

        foreach (var session in planned)
        {
            var clash = existing.FirstOrDefault(e => (e.StartsAt - session.StartsAt).Duration() < Duration);
            if (clash is not null)
            {
                return new SavePlanningResult(
                    Error: $"La séance {Describe(session)} chevauche la séance déjà planifiée {Describe(clash)}.",
                    IsConflict: true);
            }
        }

        db.Sessions.AddRange(planned.Select(s => ToSession(s, defaultCoaches)));
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("{Count} séances enregistrées depuis le planning.", planned.Count);
        return new SavePlanningResult(Created: planned.Count);
    }

    public static DateOnly TodayInBrussels() => DateInBrussels(DateTime.UtcNow);

    public static DateOnly DateInBrussels(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, Brussels));

    /// <summary>
    /// Premier lundi à partir du lendemain de la dernière séance existante (ou d'aujourd'hui s'il n'y en a pas) :
    /// une proposition couvre toujours des semaines entières, du lundi au dimanche.
    /// </summary>
    private async Task<DateOnly> NextStartAsync(CancellationToken cancellationToken)
    {
        var today = TodayInBrussels();
        var lastStart = await db.Sessions.MaxAsync(s => (DateTime?)s.StartsAt, cancellationToken);
        var next = lastStart is null ? today : ToBrusselsDate(lastStart.Value).AddDays(1);
        if (next < today)
        {
            next = today;
        }

        return next.AddDays(((int)DayOfWeek.Monday - (int)next.DayOfWeek + 7) % 7);
    }

    private async Task<List<PlannedSession>> BuildAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var slots = await db.TimeSlots.AsNoTracking().ToListAsync(cancellationToken);
        var closures = await LoadClosuresAsync(from, to, cancellationToken);

        var fromUtc = ToUtc(from, TimeOnly.MinValue);
        var toUtc = ToUtc(to.AddDays(1), TimeOnly.MinValue);

        // Sessions already generated in this period: (time slot, start) pairs
        var existing = (await db.Sessions
                .Where(s => s.TimeSlotId != null && s.StartsAt >= fromUtc && s.StartsAt < toUtc)
                .Select(s => new { s.TimeSlotId, s.StartsAt })
                .ToListAsync(cancellationToken))
            .Select(s => (s.TimeSlotId!.Value, s.StartsAt))
            .ToHashSet();

        var now = DateTime.UtcNow;
        var sessions = new List<PlannedSession>();

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (FindClosure(date, closures) is not null)
            {
                continue;
            }

            foreach (var slot in slots.Where(s => s.DayOfWeek == date.DayOfWeek).OrderBy(s => s.StartTime))
            {
                var startsAt = ToUtc(date, slot.StartTime);

                if (startsAt <= now || existing.Contains((slot.Id, startsAt)))
                {
                    continue;   // already started or already generated
                }

                sessions.Add(new PlannedSession(slot.ActivityType, startsAt, Session.DefaultMaxParticipants, slot.Id));
            }
        }

        return sessions;
    }

    private Task<List<Closure>> LoadClosuresAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.Closures
            .AsNoTracking()
            .Where(c => c.StartDate <= to && c.EndDate >= from)
            .ToListAsync(cancellationToken);

    private static Closure? FindClosure(DateOnly date, List<Closure> closures) =>
        closures.FirstOrDefault(c => c.StartDate <= date && date <= c.EndDate);

    private async Task<Dictionary<int, int?>> LoadDefaultCoachesAsync(CancellationToken cancellationToken) =>
        await db.TimeSlots
            .AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.DefaultCoachId, cancellationToken);

    private static Session ToSession(PlannedSession planned, Dictionary<int, int?> defaultCoaches) => new()
    {
        ActivityType = planned.ActivityType,
        StartsAt = planned.StartsAt,
        MaxParticipants = planned.MaxParticipants,
        TimeSlotId = planned.TimeSlotId,
        CoachId = planned.TimeSlotId is { } slotId ? defaultCoaches.GetValueOrDefault(slotId) : null
    };

    private static string Describe(PlannedSession session) =>
        $"{session.ActivityType} du {Moment(session.StartsAt)}";

    private static string Moment(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, Brussels).ToString("dddd d MMMM yyyy 'à' HH:mm", French);

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static DateOnly ToBrusselsDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, Brussels));

    internal static DateTime ToUtc(DateOnly date, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time, DateTimeKind.Unspecified), Brussels);
}
