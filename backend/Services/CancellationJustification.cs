namespace backend.Services;

public sealed record CancellationJustification(string? Comment, byte[]? Proof, string? ProofContentType);
