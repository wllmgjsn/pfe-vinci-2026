namespace backend.Contracts.ScheduledSessions;

public record SessionParticipantResponse(
    int ClientId,
    string FirstName,
    string LastName,
    string Status,
    string SubscriptionPlanName,
    string SubscriptionStatus);
