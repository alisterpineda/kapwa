namespace Kapwa.Api.Rest;

// The address's query parameters as the list queries' Parse methods read them: each name with every value given for it.
internal static class ListParameters
{
    public static Dictionary<string, string[]> Of(HttpRequest request) =>
        request.Query.ToDictionary(p => p.Key, p => p.Value.OfType<string>().ToArray());
}
