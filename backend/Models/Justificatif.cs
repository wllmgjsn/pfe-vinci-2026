namespace backend.Models;

/// <summary>Proof of absence linked to a reservation by the same ClientId and SessionId key.</summary>
public class Justificatif
{
    public int ClientId { get; set; }
    public int SessionId { get; set; }
    public Reservation Reservation { get; set; } = null!;

    public string? Comment { get; set; }

    /// <summary>Supporting file deleted after a decision or at the client's request under the GDPR.</summary>
    public byte[]? Proof { get; set; }
    public string? ProofContentType { get; set; }

    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }

    /// <summary>The centre's decision. A null value means it is pending.</summary>
    public bool? Accepted { get; set; }
}
