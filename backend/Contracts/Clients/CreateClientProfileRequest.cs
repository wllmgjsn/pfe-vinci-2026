namespace backend.Contracts.Clients;

public sealed record CreateClientProfileRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    DateOnly? BirthDate,
    string? Address);
