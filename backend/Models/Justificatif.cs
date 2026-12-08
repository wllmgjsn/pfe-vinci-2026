namespace backend.Models;

/// <summary>Justificatif d'absence lié à une réservation (même clé ClientId + SessionId).</summary>
public class Justificatif
{
    public int ClientId { get; set; }
    public int SessionId { get; set; }
    public Reservation Reservation { get; set; } = null!;

    public string? Comment { get; set; }

    /// <summary>Fichier justificatif, supprimé après la décision ou à la demande du client (RGPD).</summary>
    public byte[]? Proof { get; set; }
    public string? ProofContentType { get; set; }

    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }

    /// <summary>Décision du centre ; null = en attente.</summary>
    public bool? Accepted { get; set; }
}
