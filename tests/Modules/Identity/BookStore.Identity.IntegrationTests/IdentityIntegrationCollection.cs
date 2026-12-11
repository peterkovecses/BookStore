namespace BookStore.Identity.IntegrationTests;

/// <summary>
/// Shares one <see cref="IdentityFactory"/> (one SQL Server and one Mailpit container) across the serialized collection.
/// </summary>
[CollectionDefinition("Identity Integration")]
public sealed class IdentityIntegrationCollection : ICollectionFixture<IdentityFactory>;
