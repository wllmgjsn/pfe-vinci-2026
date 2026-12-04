namespace backend.Contracts.Clients;

// Email is null for a client who is only reachable by phone.
public sealed record ClientDetailsResponse(
    int Id,
    string FirstName,
    string LastName,
    string? Email,
    string? PhoneNumber,
    DateOnly? BirthDate,
    string? Address,
    DateTime CreatedAt);
