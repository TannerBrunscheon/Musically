namespace Musically.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class RoundPersistenceCollection : ICollectionFixture<RoundPersistenceDatabaseFixture>
{
    public const string Name = nameof(RoundPersistenceCollection);
}
