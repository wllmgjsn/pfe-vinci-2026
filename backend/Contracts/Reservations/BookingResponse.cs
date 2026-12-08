namespace backend.Contracts.Reservations;

public sealed record BookingResponse(int SessionId, int RemainingPlaces, int RemainingCredits, string PlanName);
