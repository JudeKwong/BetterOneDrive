namespace BetterOneDrive.Core.Models;

/// <summary>Stage of a transfer. Callers can show verification and completion separately.</summary>
public enum TransferPhase
{
    Transferring,
    Verifying,
    Completed
}

/// <summary>A transfer progress sample. <see cref="Verified"/> is null when no remote hash was available.</summary>
public readonly record struct TransferProgress(
    long Transferred,
    long? Total,
    TransferPhase Phase = TransferPhase.Transferring,
    bool? Verified = null,
    string? Message = null)
{
    public double Percentage => Total is > 0
        ? Math.Clamp(Transferred * 100d / Total.Value, 0d, 100d)
        : 0d;
}

/// <summary>Raised when the downloaded or uploaded bytes do not match the OneDrive hash.</summary>
public sealed class TransferVerificationException : Exception
{
    public TransferVerificationException(string message)
        : base(message)
    {
    }
}
