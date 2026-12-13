namespace Kapwa.Core.Media;

// What an operator allows to be stored.
public sealed record MediaLimits(long MaxHoldingFileBytes)
{
    public const long DefaultMaxHoldingFileBytes = 4_294_967_296;

    // A person's framed photo: a 1024-pixel JPEG is far below it.
    public const long PersonPhotoBytes = 2_097_152;

    // The original uploaded with a photo, which becomes a source file; the operator's cap applies when it is lower.
    public const long PhotoOriginalBytes = 52_428_800;
}
