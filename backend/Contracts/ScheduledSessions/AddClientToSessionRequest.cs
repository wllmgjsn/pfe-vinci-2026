namespace backend.Contracts.ScheduledSessions;

public sealed record AddClientToSessionRequest(int ClientId, bool ConfirmOverride = false);
