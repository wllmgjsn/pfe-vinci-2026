namespace backend.Contracts.Clients;

public sealed record ClientSearchResult(int Id, string FirstName, string LastName, string? Email, string? PhoneNumber);
