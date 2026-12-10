using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;
using backend.Data;
using backend.Endpoints;
using backend.Models;
using backend.Security;
using backend.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace backend.Tests;

public sealed class AuthorizationTests
{
    [Fact]
    public async Task AnonymousUsersCanAccessOnlyThePublicRoutes()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/sessions")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/subscription-plans")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/_test/fallback")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/clients?query=Sam")).StatusCode);

        using var registration = await client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Sam",
            lastName = "Client",
            email = "sam@example.com",
            birthDate = "1990-01-01",
            address = "Rue Exemple 1",
            password = "password123"
        });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);

        using var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "absent@example.com",
            password = "password123"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task PublicSubscriptionPlansIncludeActivePlansForEveryActivity()
    {
        using var server = CreateServer();
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SubscriptionPlans.AddRange(
                CreatePlan(ActivityType.Aquabike, "Aquabike pack"),
                CreatePlan(ActivityType.Aquagym, "Aquagym pack"),
                CreatePlan(ActivityType.Aquapower, "Aquapower pack"),
                CreatePlan(ActivityType.Aquagym, "Inactive pack", isActive: false));
            await db.SaveChangesAsync();
        }

        using var client = server.CreateClient();
        using var response = await client.GetAsync("/api/subscription-plans");
        var plans = await response.Content.ReadFromJsonAsync<ActivityPlanResponse[]>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(plans);
        Assert.Equal(
            ["Aquabike", "Aquagym", "Aquapower"],
            plans.Select(plan => plan.ActivityType));
        Assert.DoesNotContain(plans, plan => plan.Name == "Inactive pack");
    }

    [Fact]
    public async Task AdminCanCreateAndDeactivateMixedSubscriptionPlans()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();
        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/admin/subscription-plans")
        {
            Content = JsonContent.Create(new
            {
                activityType = "Aquabike",
                name = "5 Aquabike + 5 Aquapower - 15 semaines",
                price = 130m,
                sessionCount = 10,
                validityDuration = 15,
                durationUnit = "Week",
                secondaryActivityType = "Aquapower",
                secondarySessionCount = 5
            })
        };
        create.Headers.Add("X-Test-Role", Role.Admin.ToString());
        using var created = await client.SendAsync(create);
        var plan = await created.Content.ReadFromJsonAsync<ActivityPlanResponse>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.NotNull(plan);
        Assert.Equal("Aquapower", plan.SecondaryActivityType);
        Assert.Equal(5, plan.SecondarySessionCount);

        using var deactivate = new HttpRequestMessage(
            HttpMethod.Delete, $"/api/admin/subscription-plans/{plan.Id}");
        deactivate.Headers.Add("X-Test-Role", Role.Admin.ToString());
        using var deactivated = await client.SendAsync(deactivate);
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);

        using var managed = await SendAsRole(client, "/api/admin/subscription-plans", Role.Admin);
        var managedPlans = await managed.Content.ReadFromJsonAsync<ActivityPlanResponse[]>();
        Assert.Equal(HttpStatusCode.OK, managed.StatusCode);
        Assert.Contains(managedPlans!, item => item.Id == plan.Id && !item.IsActive);

        using var publicPlans = await client.GetAsync("/api/subscription-plans");
        var availablePlans = await publicPlans.Content.ReadFromJsonAsync<ActivityPlanResponse[]>();
        Assert.DoesNotContain(availablePlans!, item => item.Id == plan.Id);
    }

    [Fact]
    public async Task OnlyAdminsCanReadThePlanningCoverage()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/planning/coverage")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/planning/coverage", Role.Student)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/planning/coverage", Role.Client)).StatusCode);
        using var admin = await SendAsRole(client, "/api/planning/coverage", Role.Admin);
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        Assert.Contains("\"isSufficient\":false", await admin.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task RoleProtectedEndpointsReturnExpectedUnauthorizedAndForbiddenResponses()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK,
            (await SendAsRole(client, "/api/clients?query=Sam", Role.Student)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await SendAsRole(client, "/api/clients?query=Sam", Role.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/clients?query=Sam", Role.Client)).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await SendAsRole(client, "/api/timeslots?activity=Aquabike", Role.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/timeslots?activity=Aquabike", Role.Student)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/clients/1", Role.Student, method: HttpMethod.Delete)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await SendAsRole(client, "/api/clients/1", Role.Admin, method: HttpMethod.Delete)).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await SendAsRole(client, "/api/subscriptions/me", Role.Client)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/subscriptions/me", Role.Admin)).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await SendAsRole(client, "/api/justificatifs", Role.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/justificatifs", Role.Student)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/justificatifs", Role.Client)).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await SendAsRole(client, "/api/staff-accounts", Role.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsRole(client, "/api/staff-accounts", Role.Student)).StatusCode);

        using var temporaryPasswordRequest = new HttpRequestMessage(HttpMethod.Get, "/api/staff-accounts");
        temporaryPasswordRequest.Headers.Add("X-Test-Role", Role.Admin.ToString());
        temporaryPasswordRequest.Headers.Add("X-Test-Temporary-Password", "true");
        using var temporaryPasswordResponse = await client.SendAsync(temporaryPasswordRequest);
        Assert.Equal(HttpStatusCode.Forbidden, temporaryPasswordResponse.StatusCode);

        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User
            {
                Role = Role.Admin,
                FirstName = "Admin",
                LastName = "Test",
                Email = "admin@example.com",
                PasswordHash = "test-hash",
                MustChangePassword = true
            });
            await db.SaveChangesAsync();
        }

        using var temporarySessionRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/session");
        temporarySessionRequest.Headers.Add("X-Test-Role", Role.Admin.ToString());
        temporarySessionRequest.Headers.Add("X-Test-Temporary-Password", "true");
        using var temporarySessionResponse = await client.SendAsync(temporarySessionRequest);
        Assert.Equal(HttpStatusCode.OK, temporarySessionResponse.StatusCode);
        Assert.Contains(
            "\"id\":1,\"firstName\":\"Admin\",\"role\":\"Admin\",\"mustChangePassword\":true",
            await temporarySessionResponse.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(Role.Client, HttpStatusCode.Forbidden)]
    [InlineData(Role.Student, HttpStatusCode.Forbidden)]
    [InlineData(Role.Admin, HttpStatusCode.NotFound)]
    public async Task OnlyAdminsCanManageClientSubscriptions(Role? role, HttpStatusCode expected)
    {
        using var server = CreateServer();
        using var client = server.CreateClient();
        const string path = "/api/clients/1/subscriptions/42";

        using var update = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = JsonContent.Create(new { sessionsUsed = 1, startDate = "2026-12-10", endDate = "2026-12-20", reason = "Correction" })
        };
        using var removal = new HttpRequestMessage(HttpMethod.Post, path + "/remove")
        {
            Content = JsonContent.Create(new { reason = "Doublon" })
        };
        if (role is { } authenticatedRole)
        {
            update.Headers.Add("X-Test-Role", authenticatedRole.ToString());
            removal.Headers.Add("X-Test-Role", authenticatedRole.ToString());
        }

        using var updateResponse = await client.SendAsync(update);
        using var removalResponse = await client.SendAsync(removal);
        Assert.Equal(expected, updateResponse.StatusCode);
        Assert.Equal(expected, removalResponse.StatusCode);
    }

    [Fact]
    public async Task ClientProfileReadsAndUpdatesUseOnlyTheAuthenticatedClientsId()
    {
        using var server = CreateServer();
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.AddRange(
                new User
                {
                    Role = Role.Client,
                    FirstName = "Alice",
                    LastName = "Connectee",
                    Email = "alice@example.com",
                    PasswordHash = "hash-1"
                },
                new User
                {
                    Role = Role.Client,
                    FirstName = "Secret",
                    LastName = "Autre",
                    Email = "secret@example.com",
                    PasswordHash = "hash-2",
                    PhoneNumber = "0470123456"
                });
            await db.SaveChangesAsync();
        }

        using var client = server.CreateClient();
        using var profile = await SendAsRole(client, "/api/account/profile", Role.Client, userId: 1);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        var profileJson = await profile.Content.ReadAsStringAsync();
        Assert.Contains("Alice", profileJson);
        Assert.DoesNotContain("Secret", profileJson);

        using var otherClientProfile = await SendAsRole(client, "/api/clients/2", Role.Client, userId: 1);
        Assert.Equal(HttpStatusCode.Forbidden, otherClientProfile.StatusCode);

        using var update = new HttpRequestMessage(HttpMethod.Put, "/api/account/profile")
        {
            Content = JsonContent.Create(new
            {
                firstName = "Alice Updated",
                lastName = "Connectee",
                phoneNumber = (string?)null,
                birthDate = (DateOnly?)null,
                address = (string?)null
            })
        };
        update.Headers.Add("X-Test-Role", Role.Client.ToString());
        update.Headers.Add("X-Test-User-Id", "1");
        using var updateResponse = await client.SendAsync(update);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        using var verifyScope = server.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("Alice Updated", (await verifyDb.Users.SingleAsync(user => user.Id == 1)).FirstName);
        Assert.Equal("Secret", (await verifyDb.Users.SingleAsync(user => user.Id == 2)).FirstName);
        Assert.Equal("0470123456", (await verifyDb.Users.SingleAsync(user => user.Id == 2)).PhoneNumber);
    }

    private static async Task<HttpResponseMessage> SendAsRole(
        HttpClient client,
        string path,
        Role? role,
        int userId = 1,
        HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        if (role is not null)
        {
            request.Headers.Add("X-Test-Role", role.Value.ToString());
            request.Headers.Add("X-Test-User-Id", userId.ToString());
        }

        return await client.SendAsync(request);
    }

    private static TestApplication CreateServer()
    {
        var databaseName = Guid.NewGuid().ToString();
        var host = new HostBuilder()
            .ConfigureWebHost(webHost => webHost
                .UseTestServer()
                .ConfigureServices(services =>
            {
                services.AddRouting();
                services.AddDbContext<AppDbContext>(options =>
                    options.UseInMemoryDatabase(databaseName));
                services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
                services.AddScoped<IAccountService, AccountService>();
                services.AddScoped<SessionGenerator>();
                services.AddScoped<SessionService>();
                services.AddScoped<BookingService>();
                services.AddScoped<ReservationHistoryService>();
                services.AddScoped<JustificatifService>();
                services.AddScoped<SubscriptionService>();
                services.AddScoped<SubscriptionPurchaseService>();
                services.AddScoped<TimeSlotService>();
                services.AddSingleton(TimeProvider.System);
                services.AddScoped<PlanningCoverageService>();
                services.AddAuthentication(TestAuthenticationHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                        TestAuthenticationHandler.SchemeName, _ => { });
                services.AddAuthorization(AuthorizationConfiguration.Configure);
                services.ConfigureHttpJsonOptions(options =>
                    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
            })
            .Configure(app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseMiddleware<TemporaryPasswordChangeMiddleware>();
                app.UseAuthorization();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapAuthEndpoints();
                    endpoints.MapSubscriptionPlanEndpoints();
                    endpoints.MapSessionEndpoints();
                    endpoints.MapReservationHistoryEndpoints();
                    endpoints.MapJustificatifEndpoints();
                    endpoints.MapClientEndpoints();
                    endpoints.MapAccountEndpoints();
                    endpoints.MapSubscriptionEndpoints();
                    endpoints.MapSubscriptionPurchaseEndpoints();
                    endpoints.MapTimeSlotEndpoints();
                    endpoints.MapPlanningEndpoints();
                    endpoints.MapGet("/_test/fallback", () => Results.Ok());
                });
            }))
            .Start();

        return new TestApplication(host);
    }

    private static SubscriptionPlan CreatePlan(
        ActivityType activityType,
        string name,
        bool isActive = true) =>
        new()
        {
            ActivityType = activityType,
            Name = name,
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 10,
            DurationUnit = DurationUnit.Week,
            IsActive = isActive
        };

    private sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Test";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out var role))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var userId = Request.Headers["X-Test-User-Id"].FirstOrDefault() ?? "1";
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, userId),
                new(ClaimTypes.Role, role.ToString())
            };
            if (Request.Headers.ContainsKey("X-Test-Temporary-Password"))
            {
                claims.Add(new Claim(TemporaryPasswordChange.ClaimType, bool.TrueString));
            }

            var identity = new ClaimsIdentity(
                claims,
                SchemeName);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }

    }

    private sealed class TestApplication(IHost host) : IDisposable
    {
        private readonly TestServer _server = host.GetTestServer();

        public IServiceProvider Services => host.Services;

        public HttpClient CreateClient() => _server.CreateClient();

        public void Dispose() => host.Dispose();
    }
}
