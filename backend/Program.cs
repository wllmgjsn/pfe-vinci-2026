using backend.Data;
using backend.Endpoints;
using backend.Models;
using backend.Security;
using backend.Services;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

if (!Uri.TryCreate(
        builder.Configuration["PasswordReset:FrontendBaseUrl"],
        UriKind.Absolute,
        out var frontendBaseUri))
{
    throw new InvalidOperationException(
        "Configure PasswordReset:FrontendBaseUrl with the public frontend URL.");
}

var keyDirectory = builder.Configuration["DataProtection:KeyDirectory"];
if (string.IsNullOrWhiteSpace(keyDirectory))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "Configure DataProtection:KeyDirectory to a persistent shared directory.");
    }

    keyDirectory = Path.Combine(builder.Environment.ContentRootPath, ".data-protection-keys");
}

if (!Path.IsPathFullyQualified(keyDirectory))
{
    keyDirectory = Path.GetFullPath(keyDirectory, builder.Environment.ContentRootPath);
}

Directory.CreateDirectory(keyDirectory);
builder.Services.AddDataProtection()
    .SetApplicationName("Kineline")
    .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddTransient<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddOptions<SmtpEmailOptions>()
    .Bind(builder.Configuration.GetSection("Email:Smtp"))
    .Validate(options => options.IsValid(), "Email:Smtp configuration is invalid.")
    .ValidateOnStart();
builder.Services.AddOptions<PasswordResetOptions>()
    .Bind(builder.Configuration.GetSection("PasswordReset"))
    .Validate(options =>
            Uri.TryCreate(options.FrontendBaseUrl, UriKind.Absolute, out var frontendUri)
            && (builder.Environment.IsDevelopment()
                ? frontendUri.Scheme == Uri.UriSchemeHttp || frontendUri.Scheme == Uri.UriSchemeHttps
                : frontendUri.Scheme == Uri.UriSchemeHttps),
        "PasswordReset:FrontendBaseUrl must be an absolute URL (HTTPS outside Development).")
    .ValidateOnStart();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(PasswordResetEndpoints.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
builder.Services.AddScoped<SessionGenerator>();
builder.Services.AddScoped<PlanningCoverageService>();
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
    policy.WithOrigins(frontendBaseUri.GetLeftPart(UriPartial.Authority))
        .AllowAnyHeader()
        .AllowAnyMethod()));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "kineline.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            var userIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var passwordVersion = context.Principal?.FindFirstValue(PasswordHashVersion.ClaimType);
            var passwordChangeRequired = context.Principal?.HasClaim(
                TemporaryPasswordChange.ClaimType, bool.TrueString) ?? false;
            if (!int.TryParse(userIdValue, out var userId)
                || passwordVersion is null
                || passwordVersion.Length != 64)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }

            var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var account = await db.Users
                .AsNoTracking()
                .Where(user => user.Id == userId)
                .Select(user => new
                {
                    user.PasswordHash,
                    user.IsActive,
                    user.MustChangePassword
                })
                .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
            if (account is null
                || !account.IsActive
                || !PasswordHashVersion.Matches(passwordVersion, account.PasswordHash)
                || account.MustChangePassword != passwordChangeRequired)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<ReservationHistoryService>();
builder.Services.AddScoped<JustificatifService>();
builder.Services.AddScoped<SubscriptionService>();
builder.Services.AddScoped<SubscriptionPurchaseService>();
builder.Services.AddScoped<TimeSlotService>();
builder.Services.AddScoped<ClosureService>();
builder.Services.AddHostedService<UnderbookedSessionWorker>();
builder.Services.AddHostedService<PlanningReminderWorker>();
builder.Services.AddAuthorization(AuthorizationConfiguration.Configure);
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.Migrate();
    }
}

await DbSeeder.SeedAsync(app.Services);
await DbSeeder.SeedSubscriptionPlansAsync(app.Services);
await DbSeeder.SeedSubscriptionsAsync(app.Services);
await DbSeeder.SeedTimeSlotsAsync(app.Services);
await DbSeeder.SeedSessionsAsync(app.Services);
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await SubscriptionPeriod.RefreshClosureDaysAsync(db, CancellationToken.None);
    await db.SaveChangesAsync();
}
if (app.Environment.IsDevelopment())
{
    await DbSeeder.SeedAttendanceReservationAsync(app.Services);
    await DbSeeder.SeedFullSessionAsync(app.Services);
    await DbSeeder.SeedPlanningReminderAsync(app.Services);
}

app.UseHttpsRedirection();
app.UseCors("Frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<TemporaryPasswordChangeMiddleware>();
app.UseAuthorization();
app.MapAuthEndpoints();
app.MapPasswordResetEndpoints();
app.MapSubscriptionPlanEndpoints();
app.MapSessionEndpoints();
app.MapReservationHistoryEndpoints();
app.MapJustificatifEndpoints();
app.MapClientEndpoints();
app.MapAccountEndpoints();
app.MapSubscriptionEndpoints();
app.MapSubscriptionPurchaseEndpoints();
app.MapTimeSlotEndpoints();
app.MapPlanningEndpoints();
app.MapClosureEndpoints();
app.MapNotificationEndpoints();

app.Run();