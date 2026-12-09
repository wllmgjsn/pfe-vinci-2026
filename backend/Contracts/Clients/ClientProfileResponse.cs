namespace backend.Contracts.Clients;

public sealed record ClientProfileResponse(int Id, string FirstName, string LastName, string? Email);
