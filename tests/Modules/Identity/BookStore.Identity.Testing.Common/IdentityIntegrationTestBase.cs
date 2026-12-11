namespace BookStore.Identity.Testing.Common;

/// <summary>
/// Base class for Identity integration tests that share an <see cref="IdentityFactory"/>.
/// </summary>
public abstract class IdentityIntegrationTestBase(IdentityFactory factory)
    : IntegrationTestBase<Program, IdentityFactory>(factory)
{
    public override ValueTask InitializeAsync()
    {
        Factory.ClearRecordedState();

        return base.InitializeAsync();
    }
}
