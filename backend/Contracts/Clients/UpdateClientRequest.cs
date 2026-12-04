namespace backend.Contracts.Clients;

// Only non-sensitive fields: email, password and role cannot be changed here.
public sealed record UpdateClientRequest(
    string? FirstName,
    string? LastName,
    string? PhoneNumber,
    DateOnly? BirthDate,
    string? Address);
