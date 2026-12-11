namespace BookStore.Testing.Common.Integration;

/// <summary>
/// Pinned container images used by integration tests, so test runs do not change when a floating tag moves.
/// </summary>
public static class ContainerImages
{
    public const string MsSql = "mcr.microsoft.com/mssql/server:2022-CU27-GDR1-ubuntu-22.04";
    public const string Mailpit = "axllent/mailpit:v1.31.2";
    public const string Azurite = "mcr.microsoft.com/azure-storage/azurite:3.35.0";
}
