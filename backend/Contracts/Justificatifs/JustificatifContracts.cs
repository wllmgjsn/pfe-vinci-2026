namespace backend.Contracts.Justificatifs;

public sealed record JustificatifDecisionRequest(bool Accepted);

// Never carries the file itself: HasProof tells whether one can be downloaded.
public sealed record JustificatifResponse(
    int ClientId,
    string ClientName,
    int SessionId,
    DateTime SessionStartsAt,
    string ActivityType,
    string? Comment,
    bool HasProof,
    string? ProofContentType,
    DateTime SubmittedAt,
    DateTime? ReviewedAt,
    bool? Accepted);
