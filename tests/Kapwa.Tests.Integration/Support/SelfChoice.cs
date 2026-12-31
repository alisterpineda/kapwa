namespace Kapwa.Tests.Integration.Support;

public static class SelfChoice
{
    // Says who the signed-in user is, or with null that they are nobody, as the web app does.
    public static Task<HttpResponseMessage> ChooseAsync(HttpClient web, Guid? personId, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/preferences/self", new { personId }, ct);
}
