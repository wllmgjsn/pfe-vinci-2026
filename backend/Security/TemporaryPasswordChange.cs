using Microsoft.AspNetCore.Http;

namespace backend.Security;

public static class TemporaryPasswordChange
{
    public const string ClaimType = "kineline:temporary-password-change-required";
    public const string EndpointPath = "/api/auth/change-temporary-password";
    public const string SessionPath = "/api/auth/session";

    public static bool IsRequired(System.Security.Claims.ClaimsPrincipal principal) =>
        principal.HasClaim(ClaimType, bool.TrueString);
}

public sealed class TemporaryPasswordChangeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (TemporaryPasswordChange.IsRequired(context.User)
            && !((HttpMethods.IsPost(context.Request.Method)
                    && (context.Request.Path == TemporaryPasswordChange.EndpointPath
                        || context.Request.Path == "/api/auth/logout"))
                || (HttpMethods.IsGet(context.Request.Method)
                    && context.Request.Path == TemporaryPasswordChange.SessionPath)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(
                new { error = "Vous devez remplacer votre mot de passe temporaire avant de continuer." },
                context.RequestAborted);
            return;
        }

        await next(context);
    }
}
