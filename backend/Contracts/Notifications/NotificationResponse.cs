namespace backend.Contracts.Notifications;

public sealed record NotificationResponse(int Id, string Message, DateTime CreatedAt);

// UserId lets the front remember, per user, when the notifications were last seen.
public sealed record MyNotificationsResponse(int UserId, IReadOnlyList<NotificationResponse> Items);