using System.Net;

using Kapwa.Api.Live;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class LiveHubTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Whoever_may_read_the_tree_may_connect_and_nobody_else()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User none) = await TestTokens.MintAsync(factory, role: UserRole.None);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient noneWeb = await WebTestClient.SignedInAsync(factory, none.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(guestWeb, ct));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(noneWeb, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await NegotiateAsync(anonymous, ct));

        HttpResponseMessage opened = await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct);
        Assert.Equal(HttpStatusCode.NoContent, opened.StatusCode);

        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(noneWeb, ct));
        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(anonymous, ct));
    }

    [Fact]
    public async Task Only_viewers_editors_and_admins_are_told_when_a_check_changes_the_issues()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { ChecksIssues = true };
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        HttpResponseMessage opened = await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct);
        Assert.Equal(HttpStatusCode.NoContent, opened.StatusCode);

        // The checks made at startup and for the access setting are over before any tab connects.
        await factory.IssuesCoveredAsync(ct);
        await using Tab editorTab = await Tab.OpenAsync(factory, await WebTestClient.SessionCookieAsync(factory, editor.Id), ct);
        await using Tab adminTab = await Tab.OpenAsync(factory, await WebTestClient.SessionCookieAsync(factory, admin.Id), ct);
        await using Tab viewerTab = await Tab.OpenAsync(factory, await WebTestClient.SessionCookieAsync(factory, viewer.Id), ct);
        await using Tab guestTab = await Tab.OpenAsync(factory, await WebTestClient.SessionCookieAsync(factory, guest.Id), ct);
        await using Tab anonymousTab = await Tab.OpenAsync(factory, cookie: null, ct);

        await ContradictionAsync(editorWeb, "Pedro Reyes", ct);
        await Eventually.TrueAsync(
            () => Task.FromResult(editorTab.Told > 0 && adminTab.Told > 0 && viewerTab.Told > 0),
            "The viewer, the editor and the admin were not told that the list changed.",
            ct);
        Assert.Equal((1, 1, 1, 0, 0), (editorTab.Told, adminTab.Told, viewerTab.Told, guestTab.Told, anonymousTab.Told));

        // A person with nothing wrong brings a check that leaves the list as it was.
        DateTimeOffset before = await CheckedAtAsync(editorWeb, ct);
        await WebTestClient.CreateAsync(editorWeb, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        await Eventually.TrueAsync(async () => await CheckedAtAsync(editorWeb, ct) > before, "No check followed the new person.", ct);

        // A connection gets its messages in order, so one sent by that check would be counted before this change's.
        await ContradictionAsync(editorWeb, "Juan Cruz", ct);
        await Eventually.TrueAsync(
            () => Task.FromResult(editorTab.Told > 1 && adminTab.Told > 1 && viewerTab.Told > 1),
            "The viewer, the editor and the admin were not told that the list changed again.",
            ct);
        Assert.Equal((2, 2, 2, 0, 0), (editorTab.Told, adminTab.Told, viewerTab.Told, guestTab.Told, anonymousTab.Told));
    }

    // A dead person with a baptism dated before their birth.
    private static async Task ContradictionAsync(HttpClient web, string name, CancellationToken ct)
    {
        Guid person = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = name }, ct);
        foreach ((string type, string date) in new[] { ("death", "1950"), ("birth", "1892"), ("baptism", "1890") })
        {
            HttpResponseMessage added = await WebTestClient.SendJsonAsync(
                web, HttpMethod.Post, $"/api/persons/{person}/facts", new { type, date }, ct);
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        }
    }

    private static async Task<DateTimeOffset> CheckedAtAsync(HttpClient web, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(web, "/api/issues", ct)).GetProperty("checkedAt").GetDateTimeOffset();

    // The connection an open tab keeps to the hub, which counts the times it is told that the issues changed.
    private sealed class Tab : IAsyncDisposable
    {
        private readonly HubConnection _connection;
        private int _told;

        private Tab(HubConnection connection)
        {
            _connection = connection;
            connection.On("issuesChanged", () => { Interlocked.Increment(ref _told); });
        }

        public int Told => Volatile.Read(ref _told);

        // Connects with the session in the cookie given, or as someone with no session. The test server takes no socket,
        // so the connection polls.
        public static async Task<Tab> OpenAsync(KapwaApiFactory factory, string? cookie, CancellationToken ct)
        {
            HubConnection connection = new HubConnectionBuilder()
                .WithUrl(new Uri(factory.Server.BaseAddress, LiveHub.Path), options =>
                {
                    options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                    options.Transports = HttpTransportType.LongPolling;
                    if (cookie is not null)
                    {
                        options.Headers["Cookie"] = cookie;
                    }
                })
                .Build();
            Tab tab = new(connection);
            await connection.StartAsync(ct);
            return tab;
        }

        public ValueTask DisposeAsync() => _connection.DisposeAsync();
    }

    // The request that begins every connection, which the hub's authorization answers.
    private static async Task<HttpStatusCode> NegotiateAsync(HttpClient web, CancellationToken ct) =>
        (await web.PostAsync($"{LiveHub.Path}/negotiate?negotiateVersion=1", null, ct)).StatusCode;
}
