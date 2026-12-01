using Kapwa.Core;
using Kapwa.Core.Batches;

using Xunit;

namespace Kapwa.Tests;

public static class BatchAssert
{
    public static async Task RejectedAsync(BatchExecutor executor, Actor actor, Guid treeId, IReadOnlyList<BatchOperation> operations, string code, CancellationToken ct)
    {
        BatchRejectedException ex = await Assert.ThrowsAsync<BatchRejectedException>(
            () => executor.ExecuteAsync(actor, new BatchRequest(treeId, operations), ct));
        Assert.Equal(code, ex.Code);
    }
}