namespace Kapwa.Core;

// Who a read is for: editors and admins read everything, a viewer reads at the viewer level, and everyone else at the visitor level.
public enum Audience
{
    Full,
    Viewer,
    Visitor,
}
