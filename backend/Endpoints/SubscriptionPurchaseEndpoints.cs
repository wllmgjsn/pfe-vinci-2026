using System.Globalization;
using System.Security.Claims;
using backend.Contracts.Subscriptions;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class SubscriptionPurchaseEndpoints
{
    public static IEndpointRouteBuilder MapSubscriptionPurchaseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var clientOnly = new AuthorizeAttribute { Roles = $"{Role.Client}" };

        endpoints.MapPost("/api/subscriptions/preview", Preview)
            .RequireAuthorization(clientOnly)
            .WithName("PreviewSubscriptionPurchase")
            .WithTags("Subscriptions");
        endpoints.MapPost("/api/subscriptions", Create)
            .RequireAuthorization(clientOnly)
            .WithName("PurchaseSubscription")
            .WithTags("Subscriptions");
        endpoints.MapPost("/api/subscriptions/{subscriptionId:int}/simulate-payment", SimulatePayment)
            .RequireAuthorization(clientOnly)
            .WithName("SimulateSubscriptionPayment")
            .WithTags("Subscriptions");
        endpoints.MapPost("/api/subscriptions/{subscriptionId:int}/cancel", Cancel)
            .RequireAuthorization(clientOnly)
            .WithName("CancelSubscriptionPurchase")
            .WithTags("Subscriptions");

        // Counter sale, for the client in the URL: staff only.
        endpoints.MapPost("/api/clients/{clientId:int}/subscriptions", SellForCash)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("SellSubscriptionsForCash")
            .WithTags("Clients");

        return endpoints;
    }

    private static async Task<IResult> SellForCash(
        int clientId,
        CashSaleRequest request,
        SubscriptionPurchaseService purchaseService,
        CancellationToken cancellationToken) =>
        await purchaseService.SellForCashAsync(clientId, request, cancellationToken) switch
        {
            CashSaleStatus.Ok => Results.NoContent(),
            CashSaleStatus.ClientNotFound => Results.NotFound(),
            CashSaleStatus.InvalidPaymentMethod => Results.BadRequest(new { code = "invalid_payment_method" }),
            CashSaleStatus.InvalidSessions => Results.BadRequest(new { code = "invalid_sessions" }),
            CashSaleStatus.SessionFull => Results.Conflict(new { code = "session_full" }),
            CashSaleStatus.AlreadyBooked => Results.Conflict(new { code = "already_booked" }),
            _ => Results.BadRequest(new { code = "invalid_plans" })
        };

    private static async Task<IResult> Preview(
        PurchaseSubscriptionRequest request,
        SubscriptionPurchaseService purchaseService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!TryGetClientId(context, out _))
        {
            return Results.Unauthorized();
        }

        var result = await purchaseService.PreviewAsync(request, cancellationToken);
        return ToResult(result, summary => Results.Ok(summary));
    }

    private static async Task<IResult> Create(
        PurchaseSubscriptionRequest request,
        SubscriptionPurchaseService purchaseService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!TryGetClientId(context, out var clientId))
        {
            return Results.Unauthorized();
        }

        var result = await purchaseService.CreateAsync(clientId, request, cancellationToken);
        return ToResult(result, summary => Results.Created($"/api/subscriptions/{summary.SubscriptionId}", summary));
    }

    private static async Task<IResult> SimulatePayment(
        int subscriptionId,
        SubscriptionPurchaseService purchaseService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!TryGetClientId(context, out var clientId))
        {
            return Results.Unauthorized();
        }

        var result = await purchaseService.SimulatePaymentAsync(clientId, subscriptionId, cancellationToken);
        return ToResult(result, () => Results.Ok(result.Payment));
    }

    private static async Task<IResult> Cancel(
        int subscriptionId,
        SubscriptionPurchaseService purchaseService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!TryGetClientId(context, out var clientId))
        {
            return Results.Unauthorized();
        }

        var result = await purchaseService.CancelAsync(clientId, subscriptionId, cancellationToken);
        return ToResult(result, Results.NoContent);
    }

    // For a client's own purchase, the id comes from the cookie only, never from the request.
    private static bool TryGetClientId(HttpContext context, out int clientId) =>
        int.TryParse(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out clientId);
    private static IResult ToResult(PurchaseResult result, Func<PurchaseSummaryResponse, IResult> onOk) =>
        result.Status switch
        {
            PurchaseStatus.Ok => onOk(result.Summary!),
            PurchaseStatus.PlanNotFound or PurchaseStatus.ClientNotFound => Results.NotFound(),
            _ => throw new InvalidOperationException($"Résultat inattendu : {result.Status}.")
        };

    private static IResult ToResult(PendingPurchaseResult result, Func<IResult> onOk) =>
        result.Status switch
        {
            PendingPurchaseStatus.Ok => onOk(),
            PendingPurchaseStatus.NotFound => Results.NotFound(),
            PendingPurchaseStatus.NotPending => Results.Conflict(new { code = "not_pending" }),
            _ => throw new InvalidOperationException($"Résultat inattendu : {result.Status}.")
        };
}