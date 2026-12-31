using System.Net;
using System.Text.Json;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

// The living-people settings an admin sends to PUT /api/admin/access/living.
public static class LivingSettings
{
    // One audience's settings: the level, with source files and memos on unless a test says otherwise.
    public static object Audience(string level, bool sourceFiles = true, bool memos = true) => new { level, sourceFiles, memos };

    public static Task<HttpResponseMessage> PutLivingAsync(
        HttpClient admin, object @public, object guests, CancellationToken ct, int? recentDeathYears = null, bool infersDeaths = false) =>
        WebTestClient.SendJsonAsync(admin, HttpMethod.Put, "/api/admin/access/living", new { @public, guests, recentDeathYears, infersDeaths }, ct);

    // Sets the public's settings, with guests at Visible, and checks the admin's save went through.
    public static async Task SetPublicAsync(HttpClient admin, object @public, CancellationToken ct) =>
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(admin, @public, Audience("visible"), ct)).StatusCode);

    // Sets the guests' settings, with the public at Masked, and checks the admin's save went through.
    public static async Task SetGuestsAsync(HttpClient admin, object guests, CancellationToken ct) =>
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(admin, Audience("masked"), guests, ct)).StatusCode);

    // An audience, stored or read back, is its level and whether it has source files and memos, and nothing else.
    public static void AssertAudience(JsonElement audience, string level, bool sourceFiles, bool memos)
    {
        Assert.Equivalent(new[] { "level", "sourceFiles", "memos" }, audience.EnumerateObject().Select(p => p.Name).ToArray(), strict: true);
        Assert.Equal(level, audience.GetProperty("level").GetString());
        Assert.Equal(sourceFiles, audience.GetProperty("sourceFiles").GetBoolean());
        Assert.Equal(memos, audience.GetProperty("memos").GetBoolean());
    }
}
