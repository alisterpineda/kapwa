using ModelContextProtocol.Client;

namespace Kapwa.Tests;

/// <summary>A stand-in image and a citation to attach it to, for the media tests.</summary>
public static class TestMedia
{
    public static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Png(int padding = 16) => [.. PngSignature, .. new byte[padding]];

    public static async Task<Guid> LoadCitationAsync(McpClient client, Guid treeId, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{"ref": "a"}],
              "claims": [{"type": "baptism", "participants": [{"recordPerson": "a", "role": "child", "principal": true}]}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();
}