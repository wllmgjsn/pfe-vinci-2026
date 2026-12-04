using backend.Contracts.Auth;
using backend.Contracts.Clients;
using backend.Models;

namespace backend.Services;

public interface IAccountService
{
    Task<User?> AuthenticateClientAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<User?> GetClientAsync(int id, CancellationToken cancellationToken);

    Task<RegisterAccountResult> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken);

    Task<CreateClientProfileResult> CreateClientProfileAsync(
        CreateClientProfileRequest request,
        CancellationToken cancellationToken);

    Task<List<ClientSearchResult>> SearchClientsAsync(
        string? query,
        CancellationToken cancellationToken);
}
