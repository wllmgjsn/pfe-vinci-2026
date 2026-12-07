using Microsoft.AspNetCore.Authorization;

namespace backend.Security;

public static class AuthorizationConfiguration
{
    public static void Configure(AuthorizationOptions options)
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
    }
}
