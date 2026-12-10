namespace backend.Services;

/// <summary>
/// UC46: every morning at 08:00 Brussels time, reminds the admins to generate the planning while it does not
/// reach the booking horizon. A check missed while the application is stopped is skipped.
/// </summary>
public class PlanningReminderWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<PlanningReminderWorker> logger) : BackgroundService
{
    /// <summary>Time of the daily check, in Brussels time.</summary>
    public static readonly TimeOnly CheckTime = new(8, 0);

    private static readonly TimeZoneInfo Brussels =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    /// <summary>First check strictly after this time, in Brussels time.</summary>
    public static DateTime NextCheck(DateTime localNow)
    {
        var todayCheck = localNow.Date + CheckTime.ToTimeSpan();
        return localNow < todayCheck ? todayCheck : todayCheck.AddDays(1);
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

            await RunCheckAsync(stoppingToken);

            var now = LocalNow();
            check = NextCheck(now > check ? now : check);
        }
    }

    private DateTime LocalNow() =>
        TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, Brussels);

    private async Task RunCheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PlanningCoverageService>()
                .NotifyAdminsIfInsufficientAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Could not check the planning coverage.");
        }
    }
}
