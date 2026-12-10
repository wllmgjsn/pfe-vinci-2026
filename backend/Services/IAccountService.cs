using backend.Contracts.Account;
using backend.Contracts.Auth;
using backend.Contracts.Clients;
using backend.Models;

namespace backend.Services;

public interface IAccountService
{
    Task<User?> AuthenticateClientAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<User?> GetClientAsync(int id, CancellationToken cancellationToken);

    Task<UpdateProfileResult> UpdateProfileAsync(
        int id,
        UpdateAccountProfileRequest request,
        CancellationToken cancellationToken);

    Task<ClientDetailsResponse?> GetClientDetailsAsync(int id, CancellationToken cancellationToken);

    Task<UpdateClientResult> UpdateClientAsync(
        int id,
        UpdateClientRequest request,
        CancellationToken cancellationToken);

    Task<ClientAnonymizationResult> AnonymizeClientAsync(
        int id,
        CancellationToken cancellationToken);

    Task<RegisterAccountResult> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken);

    Task<CreateClientProfileResult> CreateClientProfileAsync(
        CreateClientProfileRequest request,
        CancellationToken cancellationToken);

    Task<List<ClientSearchResult>> SearchClientsAsync(
        string? query,
        CancellationToken cancellationToken);

    Task<List<StaffAccountResponse>> GetStaffAccountsAsync(CancellationToken cancellationToken);

    Task<CreateStaffAccountResult> CreateStaffAccountAsync(
        CreateStaffAccountRequest request,
        CancellationToken cancellationToken);

    Task<StaffAccountStatusUpdateResult> UpdateStaffAccountStatusAsync(
        int id,
        int requesterId,
        bool isActive,
        CancellationToken cancellationToken);

    Task<ChangeTemporaryPasswordResult> ChangeTemporaryPasswordAsync(
        int id,
        string? newPassword,
        CancellationToken cancellationToken);
}
