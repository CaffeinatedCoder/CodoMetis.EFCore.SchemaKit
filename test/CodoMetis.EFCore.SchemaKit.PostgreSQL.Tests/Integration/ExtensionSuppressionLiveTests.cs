using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// What <c>SuppressExtensionCreation()</c> means on the server for an extension other than
/// <c>btree_gist</c> (#388), as <c>Suppressed_the_migration_needs_the_extension_to_be_there</c>
/// shows it for that one: suppressed, the migration installs nothing, and on a database that
/// lacks <c>pg_trgm</c> PostgreSQL refuses the index. With the extension installed by other means
/// the same migration applies.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class ExtensionSuppressionLiveTests
{
    private const string Index =
        """public.role_grants | CREATE INDEX ix_role_grants_note_trgm ON public.role_grants USING gin ("Note" gin_trgm_ops)""";

    [TestMethod]
    public void Without_the_switch_the_migration_brings_the_other_extension()
    {
        using var database = new LiveDatabase();
        database.Create<ExtensionModels.Trigram>();

        CollectionAssert.AreEqual(new[] { Index }, database.Indexes());
        using var connection = database.Open();
        CollectionAssert.AreEqual(new[] { "pg_trgm" }, connection.Column("SELECT extname FROM pg_catalog.pg_extension WHERE extname = 'pg_trgm'"));
    }

    [TestMethod]
    public void Suppressed_the_migration_needs_the_other_extension_to_be_there()
    {
        using var without = new LiveDatabase();
        var refusal = Assert.ThrowsExactly<PostgresException>(without.Create<ExtensionModels.TrigramSuppressed>);
        Assert.AreEqual(PostgresErrorCodes.UndefinedObject, refusal.SqlState);
        StringAssert.Contains(refusal.MessageText, "gin_trgm_ops");

        using var with = new LiveDatabase();
        with.Execute("CREATE EXTENSION pg_trgm");
        with.Create<ExtensionModels.TrigramSuppressed>();
        CollectionAssert.AreEqual(new[] { Index }, with.Indexes());
    }
}
