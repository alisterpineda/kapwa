using Kapwa.Core.Batches;

namespace Kapwa.Api.Rest;

public static class RestResults
{
    public static IResult NotFound(string code, string message) =>
        Results.Json(new { code, message }, statusCode: StatusCodes.Status404NotFound);

    public static IResult Rejected(BatchRejectedException rejected) =>
        Results.Json(new { code = rejected.Code, message = rejected.Message }, statusCode: StatusCodes.Status400BadRequest);
}