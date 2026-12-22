namespace Kapwa.Core.Writes;

public sealed class WriteRejectedException(string code, string message, object? details = null) : Exception(message)
{
    public string Code { get; } = code;

    // What the refusal is about, for a client to read, with any text copied from records under untrusted. Null for most refusals.
    public object? Details { get; } = details;
}