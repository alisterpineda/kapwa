using Kapwa.Core.Writes;

namespace Kapwa.Api.Rest;

public static class RestResults
{
    public static IResult NotFound(string code, string message) =>
        Results.Json(new { code, message }, statusCode: StatusCodes.Status404NotFound);

    public static IResult Rejected(WriteRejectedException rejected) =>
        Results.Json(new { code = rejected.Code, message = rejected.Message }, statusCode: StatusCodes.Status400BadRequest);

    public static IResult Conflict() =>
        Results.Json(
            new { code = "conflict", message = "The record changed while this was being saved. Try again." },
            statusCode: StatusCodes.Status409Conflict);
}