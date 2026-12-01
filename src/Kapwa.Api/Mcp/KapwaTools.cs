using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Kapwa.Api.Mcp;

[McpServerToolType]
public class KapwaTools
{
    [McpServerTool(Name = "who_am_i", ReadOnly = true, UseStructuredContent = true)]
    [Description("Returns the user, client and scopes of the access token making this call.")]
    public WhoAmIResult WhoAmI(ClaimsPrincipal? user, IdentityService identity) =>
        identity.WhoAmI(ActorClaims.ToActor(user));

    [McpServerTool(Name = "create_tree", Destructive = false, UseStructuredContent = true, OutputSchemaType = typeof(CreateTreeResult))]
    [Description("Creates a new tree owned by the calling user.")]
    public async Task<CallToolResult> CreateTree(
        ClaimsPrincipal? user,
        TreeService trees,
        [Description("The name of the new tree.")] string name,
        [Description("Optional key that makes the call safe to retry: a replay with the same key returns the original response.")] string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        try
        {
            BatchResult result = await trees.CreateAsync(ActorClaims.ToActor(user), name, idempotencyKey, ct);
            JsonElement structured = JsonSerializer.SerializeToElement(
                new CreateTreeResult(result.TreeId, result.BatchId, result.Results[0].Version),
                McpJsonUtilities.DefaultOptions);
            return new CallToolResult
            {
                Content = [new TextContentBlock { Text = structured.GetRawText() }],
                StructuredContent = structured,
            };
        }
        catch (BatchRejectedException ex)
        {
            return new CallToolResult
            {
                IsError = true,
                Content = [new TextContentBlock { Text = $"{ex.Code}: {ex.Message}" }],
            };
        }
    }
}