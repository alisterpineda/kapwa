IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);

// The database lives in a named volume, so it outlasts the container and stays in step with the files in .data.
// The image tag is set before the volume, because the volume's mount path depends on it.
IResourceBuilder<PostgresDatabaseResource> kapwaDb = builder.AddPostgres("postgres")
    .WithImageTag("18")
    .WithDataVolume()
    .AddDatabase("kapwa");

// The API keeps its files in .data at the repository root, which git ignores.
string storagePath = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", ".data"));

// Keycloak is the development identity provider. Its port is fixed so the issuer the API reads stays the same
// between runs, and the realm in KeycloakRealms is imported only into an empty data volume.
IResourceBuilder<KeycloakResource> keycloak = builder.AddKeycloak("keycloak", 8085)
    .WithDataVolume()
    .WithRealmImport("./KeycloakRealms");

IResourceBuilder<Aspire.Hosting.Dotnet.DotnetProjectResource> api = builder.AddDotnetProject("api", "../Kapwa.Api/Kapwa.Api.csproj")
    .WithReference(kapwaDb)
    .WaitFor(kapwaDb)
    .WaitFor(keycloak)
    .WithEnvironment("Storage__Path", storagePath)
    .WithEnvironment("Oidc__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/kapwa"))
    .WithEnvironment("Oidc__ClientId", "kapwa-web")
    .WithEnvironment("Oidc__ClientSecret", "kapwa-dev-secret")
    // Roles come from the realm's groups, for web sign-ins and MCP tokens alike.
    .WithEnvironment("Oidc__AdminGroup", "kapwa-admins")
    .WithEnvironment("Oidc__EditorGroup", "kapwa-editors")
    .WithEnvironment("Oidc__ViewerGroup", "kapwa-viewers")
    .WithEnvironment("Oidc__GuestGroup", "kapwa-guests")
    .WithEnvironment("McpAuth__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/kapwa"))
    .WithEnvironment("McpAuth__Audience", "kapwa-mcp")
    .WithHttpHealthCheck("/health");

// The web app's dev server proxies /api and the sign-in callbacks to the API, so the browser sees one origin.
// Its port is fixed so the address stays the same between runs.
builder.AddJavaScriptApp("web", "../Kapwa.Web", "start")
    .WithReference(api)
    .WithHttpEndpoint(port: 4200, env: "PORT")
    .WaitFor(api);

// Lists the API's MCP tools and calls them, signed in through Keycloak like any other MCP client.
builder.AddMcpInspector("mcp-inspector", api, oauthClientId: "kapwa-mcp");

builder.Build().Run();