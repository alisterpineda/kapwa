using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// An instance on an empty database, with an admin, an editor and a viewer signed in to the web app.
public sealed class TestInstance : IAsyncDisposable
{
    private TestInstance(string connectionString, KapwaApiFactory factory, Actor actor, HttpClient admin, HttpClient editor, HttpClient viewer)
    {
        ConnectionString = connectionString;
        Factory = factory;
        Actor = actor;
        Admin = admin;
        Editor = editor;
        Viewer = viewer;
    }

    public string ConnectionString { get; }

    public KapwaApiFactory Factory { get; }

    // The editor, as the author of what a test writes through the services.
    public Actor Actor { get; }

    public HttpClient Admin { get; }

    public HttpClient Editor { get; }

    public HttpClient Viewer { get; }

    public static async Task<TestInstance> CreateAsync(PostgresFixture postgres)
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        return new TestInstance(
            connectionString,
            factory,
            new Actor(editor.Id, editor.UserName!, "test"),
            await WebTestClient.SignedInAsync(factory, admin.Id),
            await WebTestClient.SignedInAsync(factory, editor.Id),
            await WebTestClient.SignedInAsync(factory, viewer.Id));
    }

    public async Task<Guid> PersonAsync(string name, string sex, CancellationToken ct)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        return await TestTrees.AddPersonAsync(scope.ServiceProvider, Actor, name, sex, ct);
    }

    public async ValueTask DisposeAsync()
    {
        Admin.Dispose();
        Editor.Dispose();
        Viewer.Dispose();
        await Factory.DisposeAsync();
    }
}
