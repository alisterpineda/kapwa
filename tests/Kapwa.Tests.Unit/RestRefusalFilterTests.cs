using System.Text.Json;

using Kapwa.Api.Rest;
using Kapwa.Core.Writes;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Kapwa.Tests.Unit;

public class RestRefusalFilterTests
{
    [Fact]
    public async Task A_refusal_is_answered_with_its_code_and_the_status_for_it()
    {
        await AssertAnswer(new WriteRejectedException("invalid_date", "m"), 400, """{"code":"invalid_date","message":"m"}""");
        await AssertAnswer(new WriteRejectedException("record_not_found", "gone"), 404, """{"code":"record_not_found","message":"gone"}""");
        await AssertAnswer(new WriteRejectedException("media_not_found", "no media"), 404, """{"code":"media_not_found","message":"no media"}""");
        await AssertAnswer(new WriteRejectedException("media_missing", "no file"), 404, """{"code":"media_missing","message":"no file"}""");
        await AssertAnswer(
            new DbUpdateConcurrencyException(),
            409,
            """{"code":"conflict","message":"The record changed while this was being saved. Try again."}""");
    }

    [Fact]
    public async Task An_answer_passes_through_and_any_other_exception_propagates()
    {
        object answer = new();
        Assert.Same(answer, await Invoke(_ => ValueTask.FromResult<object?>(answer)));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Invoke(_ => throw new InvalidOperationException()));
    }

    private static async Task AssertAnswer(Exception thrown, int status, string body)
    {
        object? answer = await Invoke(_ => throw thrown);

        Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(answer).StatusCode);
        Assert.Equal(body, JsonSerializer.Serialize(Assert.IsAssignableFrom<IValueHttpResult>(answer).Value));
    }

    private static ValueTask<object?> Invoke(EndpointFilterDelegate next) =>
        new RestRefusalFilter().InvokeAsync(new DefaultEndpointFilterInvocationContext(new DefaultHttpContext()), next);
}
