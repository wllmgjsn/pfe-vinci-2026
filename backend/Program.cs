using backend.Data;
using backend.Endpoints;
using backend.Models;
using backend.Services;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<SessionGenerator>();
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
    policy.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod()));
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
    });
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<ReservationHistoryService>();
builder.Services.AddScoped<SubscriptionService>();
builder.Services.AddScoped<SubscriptionPurchaseService>();
builder.Services.AddScoped<TimeSlotService>();
builder.Services.AddScoped<ClosureService>();
builder.Services.AddAuthorization();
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
if (app.Environment.IsDevelopment())
{
    await DbSeeder.SeedAttendanceReservationAsync(app.Services);
}

app.UseHttpsRedirection();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapAuthEndpoints();
app.MapSubscriptionPlanEndpoints();
app.MapSessionEndpoints();
app.MapReservationHistoryEndpoints();
app.MapClientEndpoints();
app.MapAccountEndpoints();
app.MapSubscriptionEndpoints();
app.MapSubscriptionPurchaseEndpoints();
app.MapTimeSlotEndpoints();
app.MapPlanningEndpoints();
app.MapClosureEndpoints();

app.Run();