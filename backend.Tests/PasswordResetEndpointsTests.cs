using System.Net;
using System.Net.Http.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using backend.Endpoints;
using backend.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace backend.Tests;

public sealed class PasswordResetEndpointsTests
{
    [Fact]
    public async Task RequestReturnsTheSameResponseForExistingAndUnknownAddresses()
    {
        await using var app = await CreateTestAppAsync();
        using var client = app.GetTestClient();

        var known = await client.PostAsJsonAsync(
            "/api/auth/password-reset/request",
            new { email = "existant@example.com" });
        var unknown = await client.PostAsJsonAsync(
            "/api/auth/password-reset/request",
            new { email = "inexistant@example.com" });

        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(
            await known.Content.ReadAsStringAsync(),
            await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ResetRequestsAreRateLimited()
    {
        await using var app = await CreateTestAppAsync();
        using var client = app.GetTestClient();

        for (var index = 0; index < 5; index++)
        {
            var response = await client.PostAsJsonAsync(
                "/api/auth/password-reset/request",
                new { email = "client@example.com" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var limited = await client.PostAsJsonAsync(
            "/api/auth/password-reset/request",
            new { email = "client@example.com" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    private static async Task<WebApplication> CreateTestAppAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy(PasswordResetEndpoints.RateLimitPolicy, _ =>
                RateLimitPartition.GetFixedWindowLimiter(
                    "test",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
        });
        builder.Services.AddSingleton<IPasswordResetService, NoOpPasswordResetService>();
        var app = builder.Build();
        app.UseRateLimiter();
        app.MapPasswordResetEndpoints();
        await app.StartAsync();
        return app;
    }

    private sealed class NoOpPasswordResetService : IPasswordResetService
    {
        public Task RequestAsync(string? email, CancellationToken cancellationToken) =>
            email == "existant@example.com"
                ? Task.FromException(new System.Net.Mail.SmtpException())
                : Task.CompletedTask;

        public Task<bool> ResetPasswordAsync(
            string? token,
            string password,
            CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
