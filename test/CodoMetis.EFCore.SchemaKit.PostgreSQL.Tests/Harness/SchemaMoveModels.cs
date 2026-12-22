using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// The ways a table leaves the default schema (#544), each a pair of models. The way back is the
/// Down of the migration, which EF Core scaffolds with it.
/// </summary>
public static class SchemaMoveModels
{
    private static void Grants(ModelBuilder modelBuilder, string? schema = null, bool declared = true, bool guarded = false)
    {
        var grants = modelBuilder.Entity<RoleGrant>().ToTable("role_grants", schema);
        if (declared) grants.DeclarePostgres(pg => [pg.BTree(x => x.GranteeId, name: "ix_grantee")]);
        if (!guarded) return;

        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        grants.DeclarePostgres(pg => [pg.DeleteGuard("rc_revoked", when: x => x.RevokedOn != null)]);
    }

    public sealed class Indexed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder);
    }

    /// <summary>The table names a schema.</summary>
    public sealed class IndexedInASchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder, "grants");
    }

    /// <summary>The model gets a default schema, which moves every table that names none.</summary>
    public sealed class IndexedUnderADefaultSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder.HasDefaultSchema("app"));
    }

    /// <summary>Nothing declared: the control, and where a first declaration comes with the default schema.</summary>
    public sealed class Plain : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder, declared: false);
    }

    public sealed class PlainUnderADefaultSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder.HasDefaultSchema("app"), declared: false);
    }

    /// <summary>A row guard and its function, which is in the model's default schema.</summary>
    public sealed class Guarded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder, guarded: true);
    }

    public sealed class GuardedUnderADefaultSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder.HasDefaultSchema("app"), guarded: true);
    }
}
