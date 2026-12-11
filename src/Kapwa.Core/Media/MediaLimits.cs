namespace Kapwa.Core.Media;

// What an operator allows to be stored.
public sealed record MediaLimits(long MaxHoldingFileBytes)
{
    public const long DefaultMaxHoldingFileBytes = 4_294_967_296;
}
