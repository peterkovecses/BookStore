namespace BookStore.Identity.Testing.Common;

/// <summary>
/// Base class for Identity tests that deliver email through Mailpit with an <see cref="IdentityOutboxTestApplicationFactory"/>.
/// The database and the Mailpit inbox are reset after every test.
/// </summary>
public abstract class IdentityDeliveryTestBase(IdentityOutboxTestApplicationFactory factory)
    : IntegrationTestBase<Program, IdentityOutboxTestApplicationFactory>(factory);
