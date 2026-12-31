using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Tests.Integration.Support;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class HomeLayoutTests(PostgresFixture postgres)
{
    private const string Url = "/api/preferences/home";

    [Fact]
    public async Task An_account_keeps_its_home_layout_and_nobody_else_reads_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        object custom = new { template = (string?)null, widgets = new[] { Widget("surnames", 2), Widget("recent-people", 1) } };
        const string Stored = """{"template":null,"widgets":[{"key":"surnames","width":2},{"key":"recent-people","width":1}]}""";
        const string Unset = """{"template":null,"widgets":null}""";

        Assert.Equal(Unset, await ReadAsync(instance.Editor, ct));
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(instance.Editor, custom, ct)).StatusCode);

        Guid editor = (await WebTestClient.GetOkAsync(instance.Editor, "/api/auth/me", ct)).GetProperty("userId").GetGuid();
        using HttpClient elsewhere = await WebTestClient.SignedInAsync(instance.Factory, editor);
        Assert.Equal(Stored, await ReadAsync(elsewhere, ct));
        Assert.Equal(Unset, await ReadAsync(instance.Guest, ct));

        using HttpClient relative = await SharedPasswords.SignedInAsync(instance, "viewer", ct);
        Assert.Equal(Unset, await ReadAsync(relative, ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(relative, custom, ct)).StatusCode);

        HttpResponseMessage forged = await WebTestClient.SendAsync(
            instance.Editor, HttpMethod.Put, Url, JsonContent.Create(new { template = "family" }), withToken: false, ct);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);

        object[] refused =
        [
            new { template = "other" },
            new { template = "research", widgets = new[] { Widget("surnames", 1) } },
            new { },
            new { widgets = Enumerable.Range(0, 41).Select(i => Widget("w" + new string('x', i), 1)) },
            new { widgets = new[] { Widget("", 1) } },
            new { widgets = new[] { Widget(new string('a', 41), 1) } },
            new { widgets = new[] { Widget("Surnames", 1) } },
            new { widgets = new[] { Widget("surnames\n", 1) } },
            new { widgets = new[] { new { width = 1 } } },
            new { widgets = new object?[] { null } },
            new { widgets = new[] { Widget("surnames", 1), Widget("surnames", 2) } },
            new { widgets = new[] { Widget("surnames", 0) } },
            new { widgets = new[] { Widget("surnames", 4) } },
        ];
        foreach (object body in refused)
        {
            HttpResponseMessage response = await PutAsync(instance.Editor, body, ct);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
            Assert.Equal("invalid_value", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Assert.Equal(Stored, await ReadAsync(instance.Editor, ct));

        // A widget this server does not know may be one a newer web app does.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutAsync(instance.Editor, new { widgets = new[] { Widget("not-yet-made", 3) } }, ct)).StatusCode);
        Assert.Equal("""{"template":null,"widgets":[{"key":"not-yet-made","width":3}]}""", await ReadAsync(elsewhere, ct));

        // The whole layout is one choice, so a template takes the place of the widgets.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(instance.Editor, new { template = "research" }, ct)).StatusCode);
        Assert.Equal("""{"template":"research","widgets":null}""", await ReadAsync(elsewhere, ct));
    }

    private static object Widget(string key, int width) => new { key, width };

    private static async Task<string> ReadAsync(HttpClient web, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(web, Url, ct)).GetRawText();

    private static Task<HttpResponseMessage> PutAsync(HttpClient web, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, Url, body, ct);
}
