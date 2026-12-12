using TUnit.Core;

namespace Event.Testing.Persistence;

// Static scenario builders share only the migrated template. Every owner takes a private clone.
public static class PersistenceTestDatabases
{
    private static readonly TestDatabaseTemplate Template = new();
    private static readonly Lazy<Task> Ready = new(Template.InitializeAsync);

    internal static async Task<TestDatabase> CloneAsync()
    {
        await Ready.Value.ConfigureAwait(false);
        return await Template.CloneAsync().ConfigureAwait(false);
    }

    [After(HookType.Assembly)]
    public static async Task ReleaseTemplateAsync() => await Template.DisposeAsync();
}
