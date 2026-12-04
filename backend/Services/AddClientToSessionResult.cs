using backend.Contracts.ScheduledSessions;

namespace backend.Services;

public enum AddClientToSessionStatus
{
    Added,
    SessionNotFound,
    ClientNotFound,
    SessionUnavailable,
    AlreadyReserved,
    ConfirmationRequired,
    SubscriptionRequired
}

public sealed record AddClientToSessionResult(
    AddClientToSessionStatus Status,
    string[]? Warnings = null,
    SessionParticipantResponse? Participant = null);
