namespace Kapwa.Core.Services;

// A person's framed photo as the photo dialog sends it: the framed JPEG, the one thing it was taken from (a source file, a citation
// image or an original uploaded with it, which becomes a source file) and the frame as fractions of that original.
public sealed record PhotoUpload(
    byte[] Photo,
    Guid? FromMediaId,
    Guid? FromCitationImageId,
    Stream? Original,
    string? OriginalFileName,
    Guid? SourceId,
    string? SourceTitle,
    double FrameLeft,
    double FrameTop,
    double FrameWidth,
    double FrameHeight);

// The key the photo is stored under, and the source of the file it was taken from (null for a citation image).
public sealed record PhotoSaved(string Key, Guid? SourceId);
