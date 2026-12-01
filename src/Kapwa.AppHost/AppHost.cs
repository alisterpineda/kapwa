IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);

// The database lives in a named volume, so it outlasts the container and stays in step with the media in .data.
// The image tag is set before the volume, because the volume's mount path depends on it.
IResourceBuilder<PostgresDatabaseResource> kapwaDb = builder.AddPostgres("postgres")
    .WithImageTag("18")
    .WithDataVolume()
    .AddDatabase("kapwa");

// The API keeps its media in .data at the repository root, which git ignores.
string mediaPath = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", ".data", "media"));

builder.AddDotnetProject("api", "../Kapwa.Api/Kapwa.Api.csproj")
    .WithReference(kapwaDb)
    .WaitFor(kapwaDb)
    .WithEnvironment("Media__Path", mediaPath)
    .WithHttpHealthCheck("/health");

builder.Build().Run();