namespace backend.Services;

/// <summary>
/// UC50 : se réveille à 13 h et à 20 h (heure de Bruxelles) pour annuler les séances qui comptent
/// trop peu d'inscrits. Une échéance manquée (application arrêtée) n'est pas rattrapée.
/// </summary>
public class UnderbookedSessionWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<UnderbookedSessionWorker> logger) : BackgroundService
{
    private static readonly TimeZoneInfo Brussels =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    /// <summary>Première échéance strictement après ce moment, en heure de Bruxelles.</summary>
    public static DateTime NextCheck(DateTime localNow)
    {
        var today = localNow.Date;
        var noonCheck = today + SessionService.EveningSessionsCheckTime.ToTimeSpan();
        if (localNow < noonCheck)
        {
            return noonCheck;
        }

        var eveningCheck = today + SessionService.MorningSessionsCheckTime.ToTimeSpan();
        return localNow < eveningCheck ? eveningCheck : noonCheck.AddDays(1);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var check = NextCheck(LocalNow());
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeZoneInfo.ConvertTimeToUtc(check, Brussels) - timeProvider.GetUtcNow().UtcDateTime;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, timeProvider, stoppingToken);
            }

            await RunCheckAsync(check, stoppingToken);

            // A timer may fire slightly early: never run the same check twice.
            var now = LocalNow();
            check = NextCheck(now > check ? now : check);
        }
    }

    private DateTime LocalNow() =>
        TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, Brussels);

    private async Task RunCheckAsync(DateTime check, CancellationToken cancellationToken)
    {
        try
        {
            List<int> sessionIds;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                sessionIds = await scope.ServiceProvider.GetRequiredService<SessionService>()
                    .GetSessionsToCheckAsync(check, cancellationToken);
            }

            foreach (var sessionId in sessionIds)
            {
                // One scope per session, so that a failure does not stop the others.
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<SessionService>()
                        .CancelIfUnderbookedAsync(sessionId, cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "Could not check session {SessionId}.", sessionId);
                }
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Could not run the session check of {Check}.", check);
        }
    }
}
