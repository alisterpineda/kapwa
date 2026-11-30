namespace Kapwa.Core.Batches;

public sealed class BatchRejectedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}