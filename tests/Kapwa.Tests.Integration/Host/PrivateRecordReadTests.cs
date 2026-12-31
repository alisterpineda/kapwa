using System.Net;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using SkiaSharp;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class PrivateRecordReadTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_public_and_guests_get_nothing_of_a_private_record()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string guestToken, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        await using McpClient editorMcp = await McpTestClient.ConnectAsync(factory, editorToken);
        await using McpClient guestMcp = await McpTestClient.ConnectAsync(factory, guestToken);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("visible"), Audience("visible"), ct)).StatusCode);

        Task<JsonElement> EditAsync(string tool, string arguments) => McpTestClient.CallOkAsync(editorMcp, tool, arguments, ct);

        // A dead person, with a death at a place that three citations cite: one under the source that will be private, one that
        // stays open and one that will itself be private, all under or beside one repository.
        Guid place = await McpTestClient.CreatePlaceAsync(editorMcp, "Maribojoc", null, ct);
        Guid person = await McpTestClient.CreatePersonAsync(editorMcp, "Pedro Reyes", ct);
        Guid death = (await EditAsync(
            "create_fact",
            $$$"""{"type": "death", "date": "1900", "placeId": "{{{place}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}"""))
            .GetProperty("factId").GetGuid();

        async Task<(Guid Source, Guid Citation)> LoadAsync(string source, string locator, string nameAsWritten, string role)
        {
            JsonElement loaded = await EditAsync(
                "add_citation",
                $$$"""
                {
                  {{{source}}},
                  "citation": {"locator": "{{{locator}}}", "repositories": [{"repositoryName": "Harbour Archive"}]},
                  "names": [{"ref": "a", "personId": "{{{person}}}", "nameAsWritten": "{{{nameAsWritten}}}", "role": "{{{role}}}"}],
                  "facts": [{"factId": "{{{death}}}"}]
                }
                """);
            return (loaded.GetProperty("sourceId").GetGuid(), loaded.GetProperty("citationId").GetGuid());
        }

        (Guid hiddenSource, Guid underHidden) = await LoadAsync(
            """ "source": {"title": "Zebra ledger", "holdings": [{"repositoryName": "Harbour Archive"}]} """, "zebra folio 1", "Zed Zebrason", "witness");
        (Guid openSource, Guid openCitation) = await LoadAsync(
            """ "source": {"title": "Harbour register", "holdings": [{"repositoryName": "Harbour Archive"}]} """, "open folio 2", "Pedro Reyes", "other");
        (_, Guid hiddenCitation) = await LoadAsync($""" "sourceId": "{openSource}" """, "quokka folio 3", "Quinn Quokka", "godparent");
        Guid repository = (await WebTestClient.GetOkAsync(editorWeb, "/api/repositories/list", ct))
            .GetProperty("results")[0].GetProperty("id").GetGuid();

        Guid file = await TestMedia.UploadToSourceAsync(editorWeb, hiddenSource, null, TestImages.Image(2000, 1500, SKEncodedImageFormat.Jpeg), "zebra-scan.jpg", ct);
        Guid underHiddenImage = await TestMedia.UploadToCitationAsync(editorWeb, underHidden, TestImages.Image(600, 400, SKEncodedImageFormat.Png), ct);
        Guid hiddenImage = await TestMedia.UploadToCitationAsync(editorWeb, hiddenCitation, TestImages.Image(500, 400, SKEncodedImageFormat.Png), ct);
        HttpResponseMessage photo = await TestMedia.PhotoFormAsync(editorWeb, person, TestImages.Jpeg(512, 512), file, null, (0.1, 0.2, 0.375, 0.5), ct);
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);

        Guid openMemo = await WebTestClient.CreateAsync(editorWeb, "/api/memos", new { title = "Open musings" }, ct);
        Guid hiddenMemo = await WebTestClient.CreateAsync(
            editorWeb,
            "/api/memos",
            new { title = "Wombat theory", links = new object[] { new { personId = person }, new { memoId = openMemo } } },
            ct);
        Assert.Equal(
            HttpStatusCode.OK,
            (await WebTestClient.SendJsonAsync(
                editorWeb,
                HttpMethod.Post,
                $"/api/memos/{openMemo}/links",
                new { links = new object[] { new { sourceId = hiddenSource }, new { citationId = hiddenCitation } } },
                ct)).StatusCode);

        string[] pages =
        [
            $"/api/sources/{hiddenSource}",
            $"/api/citations/{underHidden}",
            $"/api/citations/{hiddenCitation}",
            $"/api/memos/{hiddenMemo}",
            $"/api/media/{file}",
            $"/api/media/{file}/thumbnail/small",
            $"/api/media/{underHiddenImage}",
            $"/api/media/{underHiddenImage}/thumbnail/small",
            $"/api/media/{hiddenImage}",
            $"/api/media/{hiddenImage}/thumbnail/small",
        ];
        (string Tool, string Arguments, string Refusal)[] refused =
        [
            ("get_source", $$$"""{"sourceId": "{{{hiddenSource}}}"}""", "source_not_found"),
            ("get_citation", $$$"""{"citationId": "{{{underHidden}}}"}""", "citation_not_found"),
            ("get_citation", $$$"""{"citationId": "{{{hiddenCitation}}}"}""", "citation_not_found"),
            ("get_memo", $$$"""{"memoId": "{{{hiddenMemo}}}"}""", "memo_not_found"),
            ("get_media", $$$"""{"mediaId": "{{{file}}}"}""", "media_not_found"),
            ("get_media", $$$"""{"mediaId": "{{{underHiddenImage}}}"}""", "media_not_found"),
            ("get_media", $$$"""{"mediaId": "{{{hiddenImage}}}"}""", "media_not_found"),
        ];
        string[] reads =
        [
            $"/api/persons/{person}",
            $"/api/places/{place}",
            $"/api/places/{place}/facts",
            $"/api/places/{place}/facts?scope=within",
            $"/api/repositories/{repository}",
            $"/api/sources/{openSource}",
            $"/api/citations/{openCitation}",
            $"/api/memos/{openMemo}",
            "/api/search?kind=citation&q=zebra",
            "/api/search?kind=citation&q=quokka",
            "/api/search?kind=source&q=zebra",
            "/api/search?kind=file&q=zebra",
            "/api/search?kind=person&q=quokka",
            "/api/search?kind=person&q=zebrason",
            "/api/search?kind=person&q=reyes",
            "/api/search/all?q=zebra",
            "/api/search/all?q=quokka",
            "/api/search/all?q=wombat",
            "/api/search/all?q=folio",
            "/api/citations",
            $"/api/citations?personId={person}",
            "/api/persons",
            "/api/citations/list",
            "/api/citations/list?q=quokka",
            "/api/citations/list/sources",
            "/api/citations/list/repositories",
            "/api/persons/list",
            "/api/persons/list?q=quokka",
            "/api/persons/list/surnames",
            "/api/places/list",
            "/api/places/list/parents",
            "/api/places/map",
            "/api/places/map?yearFrom=1800",
            "/api/sources/list",
            "/api/sources/list/repositories",
            "/api/repositories/list",
            "/api/files/list",
            "/api/files/list/repositories",
            "/api/files/list/sources",
            "/api/memos/list",
            $"/api/memos/list?personId={person}",
        ];

        // What an account opened and pinned, and what a shared password's browser asks the names of. These need a session.
        (string Type, Guid Id)[] keptRecords =
        [
            ("source", hiddenSource), ("citation", underHidden), ("citation", hiddenCitation), ("memo", hiddenMemo), ("citation", openCitation),
        ];
        string[] sessionReads =
        [
            "/api/preferences/recent",
            "/api/preferences/pins",
            "/api/home/records?" + string.Join('&', keptRecords.Select(r => $"record={r.Type}:{r.Id}")),
        ];
        foreach (HttpClient web in new[] { guestWeb, editorWeb })
        {
            foreach ((string type, Guid id) in keptRecords)
            {
                Assert.Equal(
                    HttpStatusCode.NoContent,
                    (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/preferences/recent", new { type, id }, ct)).StatusCode);
                Assert.Equal(
                    HttpStatusCode.NoContent,
                    (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/preferences/pins/{type}/{id}", null, ct)).StatusCode);
            }
        }

        (string Tool, string Arguments)[] toolReads =
        [
            ("search", """{"searches": [{"kind": "citation", "query": "zebra"}, {"kind": "citation", "query": "quokka"}, {"kind": "source", "query": "zebra"}, {"kind": "file", "query": "zebra"}, {"kind": "person", "query": "quokka"}, {"kind": "person", "query": "zebrason"}, {"kind": "person", "query": "reyes"}, {"kind": "citation", "query": "folio"}]}"""),
            ("get_people", $$$"""{"personIds": ["{{{person}}}"]}"""),
            ("get_place", $$$"""{"placeId": "{{{place}}}"}"""),
            ("get_source", $$$"""{"sourceId": "{{{openSource}}}"}"""),
            ("get_citation", $$$"""{"citationId": "{{{openCitation}}}"}"""),
            ("get_memo", $$$"""{"memoId": "{{{openMemo}}}"}"""),
            ("find_memos", "{}"),
            ("find_memos", $$$"""{"personId": "{{{person}}}"}"""),
        ];
        string[] hidden =
        [
            "Zebra ledger", "zebra folio", "zebra-scan", "Zed Zebrason", "quokka folio", "Quinn Quokka", "Wombat theory",
            .. new[] { hiddenSource, underHidden, hiddenCitation, hiddenMemo, file, underHiddenImage, hiddenImage }.Select(id => id.ToString()),
        ];

        // Every body the reader gets from the reads that stay open to them.
        async Task<string> EverythingAsync(HttpClient web, McpClient? mcp)
        {
            List<string> bodies = [];
            foreach (string url in web == anonymous ? reads : [.. reads, .. sessionReads])
            {
                bodies.Add((await WebTestClient.GetOkAsync(web, url, ct)).GetRawText());
            }

            foreach ((string tool, string arguments) in mcp is null ? [] : toolReads)
            {
                bodies.Add((await McpTestClient.CallOkAsync(mcp!, tool, arguments, ct)).GetRawText());
            }

            return string.Join('\n', bodies);
        }

        async Task AssertReadsAllAsync(HttpClient web, McpClient? mcp)
        {
            // The private records' own pages name the images, which no other read does.
            List<string> own = [];
            foreach (string url in pages)
            {
                HttpResponseMessage response = await web.GetAsync(url, ct);
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} answered {response.StatusCode}");
                if (response.Content.Headers.ContentType?.MediaType == "application/json")
                {
                    own.Add(await response.Content.ReadAsStringAsync(ct));
                }
            }

            foreach ((string tool, string arguments, _) in mcp is null ? [] : refused)
            {
                await McpTestClient.CallOkAsync(mcp!, tool, arguments, ct);
            }

            string everything = await EverythingAsync(web, mcp) + string.Join('\n', own);
            foreach (string token in hidden)
            {
                Assert.Contains(token, everything);
            }
        }

        async Task<(int Sources, int Citations, int Named, int CitedBy)> CountsAsync(HttpClient web)
        {
            async Task<JsonElement> RowAsync(string url, Guid id) =>
                (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("results").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);

            return (
                (await RowAsync("/api/repositories/list", repository)).GetProperty("sourceCount").GetInt32(),
                (await RowAsync("/api/sources/list", openSource)).GetProperty("citationCount").GetInt32(),
                (await RowAsync("/api/persons/list", person)).GetProperty("citations").GetInt32(),
                Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/citations/{openCitation}", ct)).GetProperty("cites").EnumerateArray())
                    .GetProperty("citedByCount").GetInt32());
        }

        async Task<(int Here, int WithPlacesWithin)> PlaceCitationsAsync(HttpClient web)
        {
            JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/places/{place}", ct);
            return (page.GetProperty("citationCount").GetInt32(), page.GetProperty("withPlacesWithin").GetProperty("citationCount").GetInt32());
        }

        await AssertReadsAllAsync(anonymous, null);
        await AssertReadsAllAsync(guestWeb, guestMcp);
        Assert.Equal((3, 3), await PlaceCitationsAsync(anonymous));
        Assert.Equal((3, 3), await PlaceCitationsAsync(guestWeb));
        Assert.Equal((2, 2, 3, 3), await CountsAsync(anonymous));
        Assert.Equal((2, 2, 3, 3), await CountsAsync(guestWeb));

        await EditAsync("update_source", $$$"""{"sourceId": "{{{hiddenSource}}}", "isPrivate": true}""");
        await EditAsync("update_citation", $$$"""{"citationId": "{{{hiddenCitation}}}", "isPrivate": true}""");
        await EditAsync("update_memo", $$$"""{"memoId": "{{{hiddenMemo}}}", "isPrivate": true}""");

        foreach ((HttpClient web, McpClient? mcp) in new[] { (anonymous, (McpClient?)null), (guestWeb, guestMcp) })
        {
            foreach (string url in pages)
            {
                HttpStatusCode status = (await web.GetAsync(url, ct)).StatusCode;
                Assert.True(status == HttpStatusCode.NotFound, $"{url} answered {status}");
            }

            foreach ((string tool, string arguments, string refusal) in mcp is null ? [] : refused)
            {
                await McpTestClient.AssertRefusedAsync(mcp!, tool, arguments, refusal, ct);
            }

            string everything = await EverythingAsync(web, mcp);
            foreach (string token in hidden)
            {
                Assert.DoesNotContain(token, everything);
            }

            foreach (string filter in new[] { $"citationId={underHidden}", $"citationId={hiddenCitation}", $"sourceId={hiddenSource}" })
            {
                Assert.Equal(0, (await WebTestClient.GetOkAsync(web, $"/api/memos/list?{filter}", ct)).GetProperty("total").GetInt32());
            }

            JsonElement shownPhoto = (await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct)).GetProperty("photo");
            Assert.Equal(JsonValueKind.Null, shownPhoto.GetProperty("fromMediaId").ValueKind);
            Assert.False(shownPhoto.GetProperty("originalRemoved").GetBoolean());
            Assert.Equal(HttpStatusCode.OK, (await web.GetAsync($"/api/persons/{person}/photo/{shownPhoto.GetProperty("key").GetString()}", ct)).StatusCode);
            Assert.Equal((1, 1, 1, 1), await CountsAsync(web));
            Assert.Equal((1, 1), await PlaceCitationsAsync(web));
        }

        foreach (string url in sessionReads)
        {
            JsonElement left = Assert.Single((await WebTestClient.GetOkAsync(guestWeb, url, ct)).GetProperty("records").EnumerateArray());
            Assert.Equal(openCitation, left.GetProperty("id").GetGuid());
        }

        foreach (string filter in new[] { $$$"""{"citationId": "{{{hiddenCitation}}}"}""", $$$"""{"sourceId": "{{{hiddenSource}}}"}""" })
        {
            Assert.Equal(0, (await McpTestClient.CallOkAsync(guestMcp, "find_memos", filter, ct)).GetProperty("total").GetInt32());
        }

        await AssertReadsAllAsync(editorWeb, editorMcp);
        Assert.Equal((2, 2, 3, 3), await CountsAsync(editorWeb));
        Assert.Equal((3, 3), await PlaceCitationsAsync(editorWeb));
    }

    [Fact]
    public async Task A_fact_backed_only_by_a_private_citation_shows_no_citation_and_is_not_unsourced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (string guestToken, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        await using McpClient editorMcp = await McpTestClient.ConnectAsync(factory, editorToken);
        await using McpClient guestMcp = await McpTestClient.ConnectAsync(factory, guestToken);

        Guid person = await McpTestClient.CreatePersonAsync(editorMcp, "Pedro Reyes", ct);
        Guid father = await McpTestClient.CreatePersonAsync(editorMcp, "Juan Reyes", ct);
        await McpTestClient.AddFactAsync(editorMcp, "death", "subject", father, "1880", ct);
        Guid uncited = await McpTestClient.AddFactAsync(editorMcp, "burial", "subject", person, "1901", ct);
        JsonElement loaded = await McpTestClient.CallOkAsync(
            editorMcp,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Family letters"},
              "citation": {"isPrivate": true},
              "names": [{"ref": "a", "personId": "{{{person}}}"}, {"ref": "b", "personId": "{{{father}}}"}],
              "facts": [{"type": "death", "date": "1900", "participants": [{"name": "a", "role": "subject"}]}],
              "relationships": [{"from": "b", "to": "a"}]
            }
            """,
            ct);
        Guid citation = loaded.GetProperty("citationId").GetGuid();

        async Task AssertUnsourcedAsync(bool cited)
        {
            foreach (JsonElement read in new[]
            {
                await WebTestClient.GetOkAsync(guestWeb, $"/api/persons/{person}", ct),
                await McpTestClient.GetPersonAsync(guestMcp, person, ct),
            })
            {
                Assert.DoesNotContain(citation.ToString(), read.GetRawText());
                JsonElement[] facts = [.. read.GetProperty("facts").EnumerateArray()];
                Assert.Equal(2, facts.Length);
                Assert.All(facts, f => Assert.Equal(!cited || f.GetProperty("id").GetGuid() == uncited, f.GetProperty("unsourced").GetBoolean()));
                Assert.Equal(!cited, Assert.Single(read.GetProperty("relationships").EnumerateArray()).GetProperty("unsourced").GetBoolean());
            }

            JsonElement row = Assert.Single(
                (await WebTestClient.GetOkAsync(guestWeb, "/api/persons/list?unsourced=has", ct)).GetProperty("results").EnumerateArray(),
                r => r.GetProperty("id").GetGuid() == person);
            Assert.Equal(cited ? 1 : 2, row.GetProperty("unsourcedFacts").GetInt32());
        }

        await AssertUnsourcedAsync(cited: true);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(editorWeb, HttpMethod.Delete, $"/api/citations/{citation}?factsAndRelationships=keep", new { }, ct)).StatusCode);
        await AssertUnsourcedAsync(cited: false);
    }
}
