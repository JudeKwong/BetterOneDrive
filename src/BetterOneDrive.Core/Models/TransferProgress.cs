namespace BetterOneDrive.Core.Models;

public readonly record struct TransferProgress(long Transferred, long? Total)
{
    public double Percentage => Total is > 0
        ? Math.Clamp(Transferred * 100d / Total.Value, 0d, 100d)
        : 0d;
}