namespace backend.Contracts.Account;

public sealed record CreatedStaffAccountResponse(
    StaffAccountResponse Account,
    string TemporaryPassword);
