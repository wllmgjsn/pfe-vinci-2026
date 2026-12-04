namespace backend.Contracts.ScheduledSessions;

public record SessionParticipantResponse(
    int ClientId,
    string FirstName,
    string LastName,
    string SubscriptionPlanName,
    string SubscriptionStatus);
