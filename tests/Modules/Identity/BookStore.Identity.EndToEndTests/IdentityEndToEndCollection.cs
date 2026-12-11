namespace BookStore.Identity.EndToEndTests;

/// <summary>
/// Shares one <see cref="IdentityFactory"/> (one SQL Server and one Mailpit container) across the serialized collection.
/// </summary>
[CollectionDefinition("Identity E2E")]
public sealed class IdentityEndToEndCollection : ICollectionFixture<IdentityFactory>;
