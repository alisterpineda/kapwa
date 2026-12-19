using System.Net;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

// The living-people settings an admin sends to PUT /api/admin/access/living.
public static class LivingSettings
{
    // One audience's settings: the surname-only form a new instance has, with source files on, changed where a test says.
    public static object Audience(
        string level,
        string givenName = "hidden",
        string surname = "full",
        bool facts = false,
        bool relationships = true,
        bool photo = false,
        bool notes = false,
        bool externalIds = false,
        bool citationsInFull = false,
        bool sourceFiles = true) => new
        {
            level,
            givenName,
            surname,
            facts,
            relationships,
            photo,
            notes,
            externalIds,
            citationsInFull,
            sourceFiles,
        };

    public static Task<HttpResponseMessage> PutLivingAsync(
        HttpClient admin, object visitors, object viewers, CancellationToken ct, int? recentDeathYears = null) =>
        WebTestClient.SendJsonAsync(admin, HttpMethod.Put, "/api/admin/access/living", new { visitors, viewers, recentDeathYears }, ct);

    // Sets the visitors' settings, with viewers at Visible, and checks the admin's save went through.
    public static async Task SetVisitorsAsync(HttpClient admin, object visitors, CancellationToken ct) =>
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(admin, visitors, Audience("visible"), ct)).StatusCode);
}
