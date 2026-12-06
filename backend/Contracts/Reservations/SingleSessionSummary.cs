using backend.Models;

namespace backend.Contracts.Reservations;

public sealed record SingleSessionSummary(ActivityType ActivityType, DateTime StartsAt, decimal Price);
