using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Api.Rest;

// Answers a refusal as the page shows it: 404 for a missing record, media file or thumbnail, 400 for any other code, 409 for a race on one row.
public sealed class RestRefusalFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (WriteRejectedException rejected) when (rejected.Code is "record_not_found" or "media_not_found" or "media_missing" or "no_thumbnail")
        {
            return RestResults.NotFound(rejected.Code, rejected.Message);
        }
        catch (WriteRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RestResults.Conflict();
        }
    }
}
