using Kapwa.Api.Auth;
using Kapwa.Core;

namespace Kapwa.Api.Rest;

public static class LanguageEndpoints
{
    public static IEndpointRouteBuilder MapLanguages(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/languages", () => Results.Ok(Languages.All)).RequireTreeRead();
        return app;
    }
}
