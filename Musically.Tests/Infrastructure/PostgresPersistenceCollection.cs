namespace Musically.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class PostgresPersistenceCollection : ICollectionFixture<PostgresDatabaseFixture>
{
    public const string Name = nameof(PostgresPersistenceCollection);
}
