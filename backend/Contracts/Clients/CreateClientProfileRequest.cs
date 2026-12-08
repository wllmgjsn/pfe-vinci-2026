namespace backend.Contracts.Clients;

public sealed record CreateClientProfileRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    string? PhoneNumber,
    DateOnly? BirthDate,
    string? Address);
