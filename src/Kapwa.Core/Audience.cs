namespace Kapwa.Core;

// Who a read is for: viewers, editors and admins read everything, a guest reads at the guest level, and everyone else as the public.
public enum Audience
{
    Full,
    Guest,
    Public,
}
