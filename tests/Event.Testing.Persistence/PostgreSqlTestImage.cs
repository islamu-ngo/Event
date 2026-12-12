namespace Event.Testing.Persistence;

/// <summary>Reads the same immutable PostgreSQL image reference that CI uses for its test services.</summary>
public static class PostgreSqlTestImage
{
    public static string Reference { get; } = ReadReference();

    private static string ReadReference()
    {
        using var resource = typeof(PostgreSqlTestImage).Assembly.GetManifestResourceStream("PostgreSqlTestImage")
            ?? throw new InvalidOperationException("The PostgreSQL test image reference was not embedded.");
        using var reader = new StreamReader(resource);
        return reader.ReadToEnd().TrimEnd('\r', '\n');
    }
}
