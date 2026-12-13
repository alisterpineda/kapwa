namespace Kapwa.Core.Reads;

public sealed record PhotoFrameView(double Left, double Top, double Width, double Height);

// FromMediaId and FromCitationImageId name what the photo was taken from, at most one of them; OriginalRemoved is true when that file or image has been removed.
public sealed record PersonPhotoView(string Key, Guid? FromMediaId, Guid? FromCitationImageId, bool OriginalRemoved, PhotoFrameView Frame);
