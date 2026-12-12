namespace Kapwa.Core.Writes;

public sealed class WriteRejectedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}