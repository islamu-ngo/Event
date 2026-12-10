using Explore.Domain;
using Explore.Persistence;

namespace Event.Testing.Persistence.TestData;

/// <summary>Builds and saves a valid <see cref="User"/> through the production global factory.</summary>
public sealed class UserBuilder
{
    private Guid? _id;
    private string? _email;
    private string _firstName = "Test";
    private string _lastName = "User";

    public UserBuilder WithId(Guid id)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(id, Guid.Empty);
        _id = id;
        return this;
    }

    public UserBuilder WithEmail(string email)
    {
        _email = email;
        return this;
    }

    public UserBuilder WithName(string firstName, string lastName)
    {
        _firstName = firstName;
        _lastName = lastName;
        return this;
    }

    /// <summary>Saves the user in <paramref name="database"/> and returns it detached.</summary>
    public async Task<User> SaveAsync(TestDatabase database, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        Guid id = _id ?? Guid.CreateVersion7();

        await using ExploreDbContext context = await database.CreateGlobalContextAsync(cancellationToken);
        var user = new User
        {
            Id = id,
            CreatedAt = database.Time.GetUtcNow().UtcDateTime,
            Pii = new UserPii
            {
                Email = _email ?? $"user-{id:N}@example.test",
                FirstName = _firstName,
                LastName = _lastName,
            },
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);
        return user;
    }
}
