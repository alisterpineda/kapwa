using System.Net;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

// The living-people settings an admin sends to PUT /api/admin/access/living.
public static class LivingSettings
{
    // One audience's settings: the level, with source files and memos on unless a test says otherwise.
    public static object Audience(string level, bool sourceFiles = true, bool memos = true) => new { level, sourceFiles, memos };

    public static Task<HttpResponseMessage> PutLivingAsync(
        HttpClient admin, object visitors, object viewers, CancellationToken ct, int? recentDeathYears = null, bool infersDeaths = false) =>
        WebTestClient.SendJsonAsync(admin, HttpMethod.Put, "/api/admin/access/living", new { visitors, viewers, recentDeathYears, infersDeaths }, ct);

    // Sets the visitors' settings, with viewers at Visible, and checks the admin's save went through.
    public static async Task SetVisitorsAsync(HttpClient admin, object visitors, CancellationToken ct) =>
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(admin, visitors, Audience("visible"), ct)).StatusCode);
}
