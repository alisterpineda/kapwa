using Kapwa.Core.Batches;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Api.Rest;

public static class RestResults
{
    public static IResult NotFound(string code, string message) =>
        Results.Json(new { code, message }, statusCode: StatusCodes.Status404NotFound);

    public static IResult Rejected(BatchRejectedException rejected) =>
        Results.Json(new { code = rejected.Code, message = rejected.Message }, statusCode: StatusCodes.Status400BadRequest);

    // Runs a write and answers a refusal as the page shows it: 404 for a missing record, 400 for any other code, 409 for a race on one row.
    public static async Task<IResult> WriteAsync(Func<Task<IResult>> write)
    {
        try
        {
            return await write();
        }
        catch (BatchRejectedException rejected) when (rejected.Code == "record_not_found")
        {
            return NotFound(rejected.Code, rejected.Message);
        }
        catch (BatchRejectedException rejected)
        {
            return Rejected(rejected);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Json(
                new { code = "conflict", message = "The record changed while this was being saved. Try again." },
                statusCode: StatusCodes.Status409Conflict);
        }
    }
}
