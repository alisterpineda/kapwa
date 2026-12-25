using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using SkiaSharp;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class LivingPeopleMediaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Switched_off_source_files_answer_not_found_and_citation_images_are_still_read()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string guestToken, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Maria is living (born 1975), and a baptism citation names her and holds an image.
        Guid citation = Guid.Empty;
        Guid source = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            Guid maria = (await creates.PersonAsync(
                actor,
                new NewPerson("Maria Santos", "female", [new NewNamePart("given", "Maria"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975"), ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    source = await writes.CreateSourceAsync(new("Baptism register"), token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("Book 3, no. 12", null, "1975", null), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Maria Santos", null, null, maria, token);
                },
                ct);
        }

        Guid image = await TestMedia.UploadToCitationAsync(editorWeb, citation, TestImages.Image(2000, 1500, SKEncodedImageFormat.Png), ct);
        Guid file = await TestMedia.UploadToSourceAsync(editorWeb, source, null, TestImages.Image(2000, 1500, SKEncodedImageFormat.Jpeg), "register.jpg", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetPublicAsync(adminWeb, Audience("masked", sourceFiles: false), ct);
        await using McpClient guestMcp = await McpTestClient.ConnectAsync(factory, guestToken);

        // Someone with no session, with the public's source files off: the image of the citation that names her is read; the source file and its thumbnail are
        // not found, and no list shows the file.
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/media/{image}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/media/{image}/thumbnail/small", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/media/{file}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/media/{file}/thumbnail/small", ct)).StatusCode);

        Assert.Empty((await WebTestClient.GetOkAsync(anonymous, $"/api/sources/{source}", ct)).GetProperty("files").EnumerateArray());
        Assert.Empty((await WebTestClient.GetOkAsync(anonymous, "/api/files/list", ct)).GetProperty("results").EnumerateArray());
        Assert.Empty((await WebTestClient.GetOkAsync(anonymous, "/api/search?kind=file&q=register", ct)).GetProperty("results").EnumerateArray());

        // A guest, with source files on and living people visible, reads both, and get_media returns them.
        foreach (Guid media in new[] { image, file })
        {
            Assert.Equal(HttpStatusCode.OK, (await guestWeb.GetAsync($"/api/media/{media}", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await guestWeb.GetAsync($"/api/media/{media}/thumbnail/small", ct)).StatusCode);
            Assert.Equal(media, (await McpTestClient.CallOkAsync(guestMcp, "get_media", GetMediaArguments(media), ct)).GetProperty("mediaId").GetGuid());
        }

        Assert.Equal(file, Assert.Single((await WebTestClient.GetOkAsync(guestWeb, $"/api/sources/{source}", ct)).GetProperty("files").EnumerateArray()).GetProperty("mediaId").GetGuid());
        Assert.Equal(file, Assert.Single((await WebTestClient.GetOkAsync(guestWeb, "/api/files/list", ct)).GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(file, Assert.Single((await WebTestClient.GetOkAsync(guestWeb, "/api/search?kind=file&q=register", ct)).GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());

        // With guests' source files off, the source file is not found for them and the citation image still returns.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("visible", sourceFiles: false), ct)).StatusCode);
        await McpTestClient.AssertRefusedAsync(guestMcp, "get_media", GetMediaArguments(file), "media_not_found", ct);
        Assert.Equal(image, (await McpTestClient.CallOkAsync(guestMcp, "get_media", GetMediaArguments(image), ct)).GetProperty("mediaId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await guestWeb.GetAsync($"/api/media/{file}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guestWeb.GetAsync($"/api/media/{file}/thumbnail/small", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guestWeb.GetAsync($"/api/media/{image}", ct)).StatusCode);
        Assert.Empty((await WebTestClient.GetOkAsync(guestWeb, $"/api/sources/{source}", ct)).GetProperty("files").EnumerateArray());

        // The public with source files on reads both.
        await SetPublicAsync(adminWeb, Audience("masked", sourceFiles: true), ct);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/media/{image}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/media/{file}", ct)).StatusCode);
    }

    private static string GetMediaArguments(Guid mediaId) => JsonSerializer.Serialize(new { mediaId });
}
