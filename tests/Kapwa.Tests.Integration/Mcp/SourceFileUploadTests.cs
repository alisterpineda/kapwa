using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Media;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class SourceFileUploadTests(PostgresFixture postgres)
{
    private static string Args(Guid sourceId, string? name = null, string? fileName = null, string? repositoryName = null) =>
        JsonSerializer.Serialize(new { sourceId, name, repositoryName, fileName });

    private static Task<string> UploadUrlAsync(McpClient client, string arguments, CancellationToken ct) =>
        TestUploads.UrlAsync(client, "create_source_file_upload", arguments, ct);

    private static async Task<JsonElement> StoredAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    private static async Task<JsonElement[]> FilesAsync(HttpClient web, Guid sourceId, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct)).GetProperty("files").EnumerateArray()];

    [Fact]
    public async Task An_upload_address_stores_one_file_on_its_source_as_the_user_who_asked_for_it_and_then_stops_working()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory, "agent-a");
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpClient anyone = factory.CreateClient();
        (Guid sourceId, _) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);

        JsonElement ticket = await McpTestClient.CallOkAsync(
            client, "create_source_file_upload", Args(sourceId, "Burial index 1920", "004012345.pdf"), ct);
        string uploadUrl = ticket.GetProperty("uploadUrl").GetString()!;
        Assert.StartsWith("http://localhost/api/media-uploads/", uploadUrl);
        Assert.Equal(MediaLimits.DefaultMaxHoldingFileBytes, ticket.GetProperty("maxBytes").GetInt64());
        Assert.InRange(ticket.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));

        // Asking for the address writes nothing.
        Assert.Empty(await FilesAsync(web, sourceId, ct));

        byte[] pdf = "%PDF-1.7 burials"u8.ToArray();
        JsonElement stored = await StoredAsync(await TestUploads.SendAsync(anyone, uploadUrl, pdf, ct), ct);
        Assert.True(stored.GetProperty("created").GetBoolean());
        Assert.Equal(sourceId, stored.GetProperty("sourceId").GetGuid());
        Assert.Equal("application/pdf", stored.GetProperty("contentType").GetString());
        Assert.Equal(pdf.Length, stored.GetProperty("byteSize").GetInt64());
        string sha = stored.GetProperty("sha256").GetString()!;
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(pdf)), sha);
        Assert.Equal(pdf, await File.ReadAllBytesAsync(factory.StoredFilePath(sha), ct));
        Guid mediaId = stored.GetProperty("mediaId").GetGuid();

        // The agent named no repository, so the file lists no holding, not even the source's only one.
        JsonElement source = await McpTestClient.CallOkAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId }), ct);
        JsonElement file = Assert.Single(source.GetProperty("files").EnumerateArray());
        Assert.Equal(mediaId, file.GetProperty("mediaId").GetGuid());
        Assert.Equal("Burial index 1920", file.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("004012345.pdf", file.GetProperty("untrusted").GetProperty("originalFileName").GetString());
        Assert.Empty(file.GetProperty("holdingIds").EnumerateArray());

        // The write is audited under the user and client that asked for the address.
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            AuditEntry audit = await db.AuditEntries.IgnoreQueryFilters().SingleAsync(a => a.RecordType == "media", ct);
            Assert.Equal(stored.GetProperty("batchId").GetGuid(), audit.BatchId);
            Assert.Equal(mediaId, audit.RecordId);
            Assert.Equal(user.Id, audit.ActorUserId);
            Assert.Equal("agent-a", audit.ClientId);
        }

        // The address stored its file, so it takes no other.
        await TestUploads.AssertRefusedAsync(await TestUploads.SendAsync(anyone, uploadUrl, "%PDF-1.7 baptisms"u8.ToArray(), ct), HttpStatusCode.NotFound, "upload_not_found", ct);
        Assert.Single(await FilesAsync(web, sourceId, ct));
    }

    [Fact]
    public async Task A_file_lists_the_holding_at_the_repository_named_and_an_unknown_one_is_refused_before_any_address_is_given()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpClient anyone = factory.CreateClient();
        (Guid sourceId, _) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A", "Parish B"], ct);
        await Rest.MediaTests.CreateSourceAsync(web, ["Archive C"], ct);
        byte[] pdf = "%PDF-1.7 burials"u8.ToArray();

        async Task<JsonElement> SentForAsync(string repositoryName) =>
            await StoredAsync(await TestUploads.SendAsync(anyone, await UploadUrlAsync(client, Args(sourceId, repositoryName: repositoryName), ct), pdf, ct), ct);

        // The one file of the source, with the names of the repositories whose holdings it lists.
        async Task<(Guid MediaId, string[] Repositories)> FileAsync()
        {
            JsonElement source = await McpTestClient.CallOkAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId }), ct);
            Dictionary<Guid, string> repositories = source.GetProperty("holdings").EnumerateArray().ToDictionary(
                h => h.GetProperty("id").GetGuid(), h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()!);
            JsonElement file = Assert.Single(source.GetProperty("files").EnumerateArray());
            return (
                file.GetProperty("mediaId").GetGuid(),
                [.. file.GetProperty("holdingIds").EnumerateArray().Select(h => repositories[h.GetGuid()]).Order(StringComparer.Ordinal)]);
        }

        JsonElement first = await SentForAsync(" Parish B ");
        Assert.True(first.GetProperty("created").GetBoolean());
        Guid mediaId = first.GetProperty("mediaId").GetGuid();
        (Guid listedId, string[] listed) = await FileAsync();
        Assert.Equal(mediaId, listedId);
        Assert.Equal(["Parish B"], listed);

        // The same bytes from another holding write no new file and add that holding to the stored one.
        JsonElement second = await SentForAsync("Archive A");
        Assert.False(second.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, second.GetProperty("mediaId").GetGuid());
        Assert.Equal(JsonValueKind.String, second.GetProperty("batchId").ValueKind);
        Assert.Equal(["Archive A", "Parish B"], (await FileAsync()).Repositories);

        // From a holding it already lists, nothing is written.
        JsonElement third = await SentForAsync("Archive A");
        Assert.False(third.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, third.GetProperty("mediaId").GetGuid());
        Assert.Equal(JsonValueKind.Null, third.GetProperty("batchId").ValueKind);
        Assert.Equal(["Archive A", "Parish B"], (await FileAsync()).Repositories);

        // Another source's holding is not this source's.
        async Task RefusedAsync(string arguments, string code) =>
            await McpTestClient.AssertRefusedAsync(client, "create_source_file_upload", arguments, code, ct);
        await RefusedAsync(Args(sourceId, repositoryName: "Archive C"), "record_not_found");
        await RefusedAsync(Args(Guid.NewGuid()), "record_not_found");
        await RefusedAsync(Args(sourceId, name: new string('n', 5000)), "invalid_text");
        await RefusedAsync(Args(sourceId, fileName: new string('f', 5000)), "invalid_text");
    }

    [Fact]
    public async Task A_file_past_the_image_limit_is_stored_and_the_route_sets_no_limit_of_its_own()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpClient anyone = factory.CreateClient();
        (Guid sourceId, _) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);

        byte[] large = new byte[MediaSniffer.MaxBytes + 1];
        "%PDF-"u8.CopyTo(large);
        JsonElement stored = await StoredAsync(await TestUploads.SendAsync(anyone, await UploadUrlAsync(client, Args(sourceId), ct), large, ct), ct);
        Assert.Equal(large.Length, stored.GetProperty("byteSize").GetInt64());

        // The test server does not enforce the web server's own limit of 30,000,000 bytes, so the route is asked whether it lifts it.
        RouteEndpoint route = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText!.TrimStart('/') == "api/media-uploads/{token}");
        IRequestSizeLimitMetadata? limit = route.Metadata.GetMetadata<IRequestSizeLimitMetadata>();
        Assert.NotNull(limit);
        Assert.Null(limit.MaxRequestBodySize);
    }

    [Fact]
    public async Task A_refused_file_stores_nothing_and_leaves_its_address_working()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString) { MaxHoldingFileBytes = 1000 };
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpClient anyone = factory.CreateClient();
        (Guid sourceId, _) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);

        JsonElement ticket = await McpTestClient.CallOkAsync(client, "create_source_file_upload", Args(sourceId), ct);
        string uploadUrl = ticket.GetProperty("uploadUrl").GetString()!;
        Assert.Equal(1000, ticket.GetProperty("maxBytes").GetInt64());

        async Task<int> RowsAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Media.IgnoreQueryFilters().CountAsync(ct);
        }

        await TestUploads.AssertRefusedAsync(await TestUploads.SendAsync(anyone, uploadUrl, new byte[1001], ct), HttpStatusCode.BadRequest, "media_too_large", ct);
        Assert.Equal(0, await RowsAsync());
        await TestUploads.AssertRefusedAsync(await TestUploads.SendAsync(anyone, uploadUrl, [], ct), HttpStatusCode.BadRequest, "invalid_media", ct);
        Assert.Equal(0, await RowsAsync());

        // A form, as curl -F sends, is not the file itself.
        using MultipartFormDataContent form = new() { { new ByteArrayContent("%PDF-1.7 burials"u8.ToArray()), "file", "register.pdf" } };
        await TestUploads.AssertRefusedAsync(await anyone.PostAsync(uploadUrl, form, ct), HttpStatusCode.BadRequest, "invalid_media", ct);
        Assert.Equal(0, await RowsAsync());

        // The same address still takes the largest file that is accepted.
        JsonElement stored = await StoredAsync(await TestUploads.SendAsync(anyone, uploadUrl, new byte[1000], ct), ct);
        Assert.Equal(1000, stored.GetProperty("byteSize").GetInt64());
        Assert.Equal(1, await RowsAsync());
    }

    [Fact]
    public async Task A_source_file_address_ends_after_ten_minutes_and_when_its_user_may_no_longer_write()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestClock clock = new();
        await using KapwaApiFactory factory = new(connectionString) { Clock = clock };

        // An admin first, so no token check below makes its user admin.
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string token, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anyone = factory.CreateClient();
        (Guid sourceId, _) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);
        byte[] pdf = "%PDF-1.7 burials"u8.ToArray();

        DateTimeOffset asked = clock.UtcNow;
        string late = await UploadUrlAsync(client, Args(sourceId), ct);
        clock.UtcNow = asked + MediaUploadTickets.Lifetime;
        await TestUploads.AssertRefusedAsync(await TestUploads.SendAsync(anyone, late, pdf, ct), HttpStatusCode.NotFound, "upload_not_found", ct);

        clock.UtcNow = asked;
        string held = await UploadUrlAsync(client, Args(sourceId), ct);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await db.Users.Where(u => u.Id == editor.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Viewer), ct);
        }

        await TestUploads.AssertRefusedAsync(await TestUploads.SendAsync(anyone, held, pdf, ct), HttpStatusCode.Forbidden, "forbidden", ct);
        Assert.Empty(await FilesAsync(web, sourceId, ct));
    }
}
