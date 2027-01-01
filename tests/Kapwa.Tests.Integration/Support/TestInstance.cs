using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// An instance on an empty database, with an admin, an editor and a guest signed in to the web app.
public sealed class TestInstance : IAsyncDisposable
{
    private TestInstance(string connectionString, KapwaApiFactory factory, Actor actor, HttpClient admin, HttpClient editor, HttpClient guest)
    {
        ConnectionString = connectionString;
        Factory = factory;
        Actor = actor;
        Admin = admin;
        Editor = editor;
        Guest = guest;
    }

    public string ConnectionString { get; }

    public KapwaApiFactory Factory { get; }

    // The editor, as the author of what a test writes through the services.
    public Actor Actor { get; }

    public HttpClient Admin { get; }

    public HttpClient Editor { get; }

    public HttpClient Guest { get; }

    public static async Task<TestInstance> CreateAsync(PostgresFixture postgres)
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        return new TestInstance(
            connectionString,
            factory,
            new Actor(editor.Id, editor.UserName!, "test"),
            await WebTestClient.SignedInAsync(factory, admin.Id),
            await WebTestClient.SignedInAsync(factory, editor.Id),
            await WebTestClient.SignedInAsync(factory, guest.Id));
    }

    public async Task<Guid> PersonAsync(string name, string sex, CancellationToken ct)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        return await TestTrees.AddPersonAsync(scope.ServiceProvider, Actor, name, sex, ct);
    }

    // Records the parent by birth.
    public async Task ParentAsync(Guid parent, Guid child, CancellationToken ct)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        await new TestCreates(scope.ServiceProvider).RelationshipAsync(Actor, new NewRelationship(parent, child), ct);
    }

    public async ValueTask DisposeAsync()
    {
        Admin.Dispose();
        Editor.Dispose();
        Guest.Dispose();
        await Factory.DisposeAsync();
    }
}
