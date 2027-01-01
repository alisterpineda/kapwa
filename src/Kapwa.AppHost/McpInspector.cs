using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

// The MCP Inspector, a web page that lists an MCP server's tools and calls them. The community package for it,
// CommunityToolkit.Aspire.Hosting.McpInspector, was made for version 1 of the Inspector: up to 17.0.2 at least, version 2 never
// turns healthy under it, and it cannot give the OAuth client. Once it supports version 2, use it and delete this file.
public sealed class McpInspectorResource(string name) : ExecutableResource(name, "npx", ".")
{
    public const string Version = "2.21.0";
}

public static class McpInspectorExtensions
{
    // Runs the Inspector for the server at /mcp on the given resource, signing in as the given public OAuth client.
    public static IResourceBuilder<McpInspectorResource> AddMcpInspector<T>(
        this IDistributedApplicationBuilder builder, string name, IResourceBuilder<T> server, string oauthClientId)
        where T : class, IResourceWithEndpoints
    {
        // The Inspector's page needs this token to call its own backend, so the dashboard's link carries it.
        ParameterResource token = ParameterResourceBuilderExtensions.CreateGeneratedParameter(
            builder, $"{name}-token", secret: true, new GenerateParameterDefault { MinLength = 32, Special = false });

        return builder.AddResource(new McpInspectorResource(name))
            .WithIconName("Wrench")
            .WithHttpEndpoint(port: 6274, env: "CLIENT_PORT", isProxied: false)
            .WithHttpHealthCheck("/")
            .WithEnvironment("MCP_AUTO_OPEN_ENABLED", "false")
            .WithEnvironment("MCP_INSPECTOR_API_TOKEN", token)
            .WithArgs(context =>
            {
                string config = JsonSerializer.Serialize(new
                {
                    mcpServers = new Dictionary<string, object>
                    {
                        [server.Resource.Name] = new
                        {
                            type = "streamable-http",
                            url = $"{server.GetEndpoint("http").Url}/mcp",
                            oauth = new { clientId = oauthClientId },
                        },
                    },
                });
                using MemoryStream content = new(Encoding.UTF8.GetBytes(config));
                string path = context.ExecutionContext.Services.GetRequiredService<IAspireStore>()
                    .GetFileNameWithContent($"{name}.json", content);

                context.Args.Add("-y");
                context.Args.Add($"@modelcontextprotocol/inspector@{McpInspectorResource.Version}");
                context.Args.Add("--config");
                context.Args.Add(path);
            })
            // Node does not read the system's trusted certificates, so it is given the development one Keycloak serves.
            .WithCertificateTrustConfiguration(context =>
            {
                context.EnvironmentVariables["NODE_EXTRA_CA_CERTS"] = context.CertificateBundlePath;
                return Task.CompletedTask;
            })
            .WithUrls(async context =>
            {
                string? value = await token.GetValueAsync(context.CancellationToken);
                foreach (ResourceUrlAnnotation url in context.Urls)
                {
                    url.Url = $"{url.Url.TrimEnd('/')}/?MCP_INSPECTOR_API_TOKEN={value}";
                    url.DisplayText = "Inspector";
                }
            })
            .WithReferenceRelationship(server.Resource)
            .WaitFor(server)
            .ExcludeFromManifest();
    }
}
