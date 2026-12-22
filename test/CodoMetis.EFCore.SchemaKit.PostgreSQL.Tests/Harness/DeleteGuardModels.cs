using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>A dossier that may not be deleted once it is closed, and the notes in it.</summary>
public sealed class Dossier
{
    public int Id { get; set; }
    public string? Status { get; set; }
    public DateOnly? ClosedOn { get; set; }
    public bool Locked { get; set; }
    public int Pages { get; set; }
    public List<Entry> Entries { get; set; } = [];
}

/// <summary>A note in a dossier, deleted with it by a cascade.</summary>
public sealed class Entry
{
    public int Id { get; set; }
    public int DossierId { get; set; }
    public bool Signed { get; set; }
}

/// <summary>What can be closed, as an interface several entity types share.</summary>
public interface IClosable
{
    DateOnly? ClosedOn { get; }
}

public sealed class Contract : IClosable
{
    public int Id { get; set; }
    public DateOnly? ClosedOn { get; set; }
}

/// <summary>Closed through another property than its own of the member's name.</summary>
public sealed class Lease : IClosable
{
    public int Id { get; set; }
    public DateOnly? ClosedOn { get; set; }
    public DateOnly? EndedOn { get; set; }

    DateOnly? IClosable.ClosedOn => EndedOn;
}

/// <summary>A TPT hierarchy: the vessel's table has the flag, the tug's its own power.</summary>
public class Vessel
{
    public int Id { get; set; }
    public bool Moored { get; set; }
}

public sealed class Tug : Vessel
{
    public int Power { get; set; }
}

/// <summary>Two types of one table, each with a rating of its own.</summary>
public class Craft
{
    public int Id { get; set; }
}

public sealed class Kite : Craft
{
    public int Rating { get; set; }
}

public sealed class Glider : Craft
{
    public int Rating { get; set; }
}

/// <summary>The models of the declared delete guard (#47).</summary>
public static class DeleteGuardModels
{
    public const string Name = "rc_dossiers_closed";

    public const string OnClosed =
        """CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."ClosedOn" IS NOT NULL) EXECUTE FUNCTION public.codometis_row_constraint();""";

    public const string DropOnClosed = "DROP TRIGGER rc_dossiers_closed ON dossiers;";

    public static readonly PgDeclaration<Dossier, PgRowConstraint.DeleteGuard> Closed =
        PgSchema.For<Dossier>().DeleteGuard(Name, when: x => x.ClosedOn != null);

    private static EntityTypeBuilder<Dossier> Dossiers(ModelBuilder modelBuilder, string table = "dossiers", string? schema = null)
    {
        modelBuilder.Entity<Entry>().ToTable("entries");
        var dossiers = modelBuilder.Entity<Dossier>().ToTable(table, schema);
        dossiers.HasMany(x => x.Entries).WithOne().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Cascade);
        return dossiers;
    }

    private static ModelBuilder Function(this ModelBuilder modelBuilder, string? schema = null)
        => modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction(schema)]);

    /// <summary>The tables alone.</summary>
    public sealed class Plain : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder);
    }

    /// <summary>The tables and the function: a guard is what is missing.</summary>
    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.Function());
    }

    /// <summary>A closed dossier is kept.</summary>
    public sealed class OnClosedDossiers : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.Function()).DeclarePostgres(_ => [Closed]);
    }

    /// <summary>The same guard under another name.</summary>
    public sealed class Renamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(_ => [Closed.Map(d => d with { Name = "rc_dossiers_kept" })]);
    }

    /// <summary>The same name over other rows.</summary>
    public sealed class OnLockedDossiers : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => x.Locked)]);
    }

    /// <summary>No condition: no dossier is deleted.</summary>
    public sealed class Always : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_dossiers")]);
    }

    /// <summary>A dossier that is no draft is kept, one without a status among them, as C# reads the lambda.</summary>
    public sealed class UnlessDraft : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_dossiers_draft", when: x => x.Status != "Draft")]);
    }

    /// <summary>Several kinds of thing in one condition: a call, a comparison, a flag and a null test.</summary>
    public sealed class Composed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_dossiers_composed", when: x => (x.Pages > 3 || !x.Locked) && x.Status!.ToLower() == "OLD {final}")]);
    }

    /// <summary>SQL written by hand, with its column by the property.</summary>
    public sealed class ByHand : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => Sql.Raw<bool>("{Status} IN ('final', 'archived')"))]);
    }

    /// <summary>SQL written by hand that names its column itself, which no row is said of.</summary>
    public sealed class ByHandWithABareColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => Sql.Raw<bool>("\"Status\" = 'final'"))]);
    }

    /// <summary>SQL written by hand that becomes the SQL of <see cref="Closed" />.</summary>
    public sealed class ClosedByHand : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => Sql.Raw<bool>("{ClosedOn} IS NOT NULL"))]);
    }

    // ---- what EF Core changes under a guard ----

    /// <summary>The guards of the models below: one on the status and one written by hand on another column.</summary>
    private static void Final(EntityTypeBuilder<Dossier> dossiers)
        => dossiers.DeclarePostgres(pg => [pg.DeleteGuard("rc_final", when: x => x.Status == "Final")]);

    public sealed class OnStatus : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Final(Dossiers(modelBuilder.Function()));
    }

    /// <summary>The column the condition reads under another name.</summary>
    public sealed class ColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var dossiers = Dossiers(modelBuilder.Function());
            dossiers.Property(x => x.Status).HasColumnName("state");
            Final(dossiers);
        }
    }

    /// <summary>The column the condition reads with another type.</summary>
    public sealed class ColumnShortened : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var dossiers = Dossiers(modelBuilder.Function());
            dossiers.Property(x => x.Status).HasMaxLength(20);
            Final(dossiers);
        }
    }

    /// <summary>The column the condition reads with another collation.</summary>
    public sealed class ColumnCollated : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var dossiers = Dossiers(modelBuilder.Function());
            dossiers.Property(x => x.Status).UseCollation("C");
            Final(dossiers);
        }
    }

    /// <summary>The column the condition reads made required.</summary>
    public sealed class ColumnRequired : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var dossiers = Dossiers(modelBuilder.Function());
            dossiers.Property(x => x.Status).IsRequired().HasDefaultValue("open");
            dossiers.DeclarePostgres(pg => [pg.DeleteGuard("rc_final", when: x => x.Status == "Final")]);
        }
    }

    /// <summary>A column the condition does not read with another type.</summary>
    public sealed class OtherColumnWidened : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var dossiers = Dossiers(modelBuilder.Function());
            dossiers.Property(x => x.Pages).HasColumnType("bigint");
            Final(dossiers);
        }
    }

    /// <summary>The column the condition read is gone, and the guard reads another.</summary>
    public sealed class ColumnGone : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var dossiers = Dossiers(modelBuilder.Function());
            dossiers.Ignore(x => x.Status);
            dossiers.DeclarePostgres(pg => [pg.DeleteGuard("rc_final", when: x => x.Locked)]);
        }
    }

    public sealed class TableRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Final(Dossiers(modelBuilder.Function(), "files"));
    }

    public sealed class TableMoved : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Final(Dossiers(modelBuilder.Function(), schema: "archive"));
    }

    /// <summary>The guard by hand, over the column under its own name and under another.</summary>
    public sealed class ByHandColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var dossiers = Dossiers(modelBuilder.Function());
            dossiers.Property(x => x.Status).HasColumnName("state");
            dossiers.DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => Sql.Raw<bool>("{Status} IN ('final', 'archived')"))]);
        }
    }

    // ---- the function a guard calls ----

    /// <summary>Two guards on two tables and no function.</summary>
    public sealed class WithoutTheFunction : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Dossiers(modelBuilder).DeclarePostgres(_ => [Closed]);
            modelBuilder.Entity<Entry>().DeclarePostgres(pg => [pg.DeleteGuard("rc_entries", functionSchema: "audit")]);
        }
    }

    /// <summary>The function in a schema of its own, and a guard that names it.</summary>
    public sealed class FunctionElsewhere : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Contract>().ToTable("contracts", "audit");
            Dossiers(modelBuilder.Function("audit")).DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => x.ClosedOn != null, functionSchema: "audit")]);
        }
    }

    /// <summary><see cref="FunctionElsewhere" />'s tables with the function and the guard's call in <c>public</c>.</summary>
    public sealed class FunctionInPublic : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Contract>().ToTable("contracts", "audit");
            Dossiers(modelBuilder.Function()).DeclarePostgres(_ => [Closed]);
        }
    }

    /// <summary>The function declared in one schema and the guard calling the one in another.</summary>
    public sealed class FunctionInTheWrongSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function("audit")).DeclarePostgres(_ => [Closed]);
    }

    /// <summary>The schema named that is the one meant when none is.</summary>
    public sealed class FunctionSchemaSaid : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => x.ClosedOn != null, functionSchema: "public")]);
    }

    /// <summary>The model's default schema is <c>public</c>, stated.</summary>
    public sealed class DefaultPublic : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.HasDefaultSchema("public").Function()).DeclarePostgres(_ => [Closed]);
    }

    /// <summary>The model's default schema is another, and the tables, the function and what the guard calls with it.</summary>
    public sealed class DefaultLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.HasDefaultSchema("ledger").Function()).DeclarePostgres(_ => [Closed]);
    }

    // ---- one guard, several tables ----

    private static EntityTypeBuilder<Levy> Levies(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Toll>().ToTable("fees", "billing");
        modelBuilder.Entity<Penalty>().ToTable("fines", "audit");
        return modelBuilder.Entity<Levy>().UseTpcMappingStrategy();
    }

    /// <summary>A guard on the root of a TPC hierarchy with tables in two schemas, and one function in a third.</summary>
    public sealed class OnATpcRoot : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Levies(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_paid", when: x => x.Cents > 0)]);
    }

    public sealed class TpcAlone : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Levies(modelBuilder.Function());
    }

    /// <summary>A guard on a type that shares its table with a sibling: the table's, and refused there.</summary>
    public sealed class OnATypeOfASharedTable : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Function().Entity<Reservation>().ToTable("reservations");
            modelBuilder.Entity<Stay>().DeclarePostgres(pg => [pg.DeleteGuard("rc_stays", when: x => x.RoomId > 0)]);
            modelBuilder.Entity<Hold>();
        }
    }

    /// <summary>A guard on the base type of a shared table: it holds for every type's rows.</summary>
    public sealed class OnTheBaseOfASharedTable : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Function().Entity<Reservation>().ToTable("reservations").DeclarePostgres(pg => [pg.DeleteGuard("rc_reservations", when: x => x.RoomId > 0)]);
            modelBuilder.Entity<Stay>();
            modelBuilder.Entity<Hold>();
        }
    }

    /// <summary>
    /// A guard on the base type of a shared table that reads a column only one derived type has
    /// (#85), beside a sibling with a property of the same name.
    /// </summary>
    public sealed class OnADerivedTypesColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Function().Entity<Craft>().ToTable("crafts").DeclarePostgres(pg => [pg.DeleteGuard("rc_crafts", when: x => ((Kite)x).Rating == 5)]);
            modelBuilder.Entity<Kite>();
            modelBuilder.Entity<Glider>();
        }
    }

    private static EntityTypeBuilder<Vessel> Vessels(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tug>().ToTable("tugs");
        return modelBuilder.Entity<Vessel>().UseTptMappingStrategy().ToTable("vessels");
    }

    /// <summary>TPT: a guard on the root is in the root's table, where the flag is.</summary>
    public sealed class OnATptRoot : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vessels(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_moored", when: x => x.Moored)]);
    }

    /// <summary>TPT: a guard on the derived type whose condition reads the base type's column, which is in another table.</summary>
    public sealed class OnATptTypeReadingTheRoot : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Vessels(modelBuilder.Function());
            modelBuilder.Entity<Tug>().DeclarePostgres(pg => [pg.DeleteGuard("rc_tugs", when: x => x.Moored)]);
        }
    }

    /// <summary>An entity split over two tables: a guard whose condition reads the second table's column, and one without a condition.</summary>
    public sealed class OnASplitEntity : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Function().Entity<Berth>().ToTable("berths")
                .SplitToTable("berth_periods", t => t.Property(x => x.Period))
                .DeclarePostgres(pg => [pg.DeleteGuard("rc_berths"), pg.DeleteGuard("rc_periods", when: x => Sql.Raw<bool>("upper_inf({Period})"))]);
    }

    // ---- over an interface ----

    private static readonly PgDeclaration<IClosable, PgRowConstraint.DeleteGuard> ClosedAnywhere =
        PgSchema.For<IClosable>().DeleteGuard("rc_closed", when: x => x.ClosedOn != null);

    public sealed class OverAnInterface : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Function().Entity<Contract>().ToTable("contracts").DeclarePostgres(_ => [ClosedAnywhere]);
    }

    /// <summary>The member is another property of the entity type than the one of its name.</summary>
    public sealed class OverAnInterfaceImplementedOtherwise : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Function().Entity<Lease>().ToTable("leases").DeclarePostgres(_ => [ClosedAnywhere]);
    }

    /// <summary>Over an interface, with a condition that reads no member: nothing to refuse, whatever implements it.</summary>
    public sealed class OverAnInterfaceWithoutACondition : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Function().Entity<Lease>().ToTable("leases").DeclarePostgres(_ => [PgSchema.For<IClosable>().DeleteGuard("rc_leases")]);
    }

    // ---- names ----

    public sealed class NamedLikeACheck : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).ToTable(t => t.HasCheckConstraint(Name, "\"Pages\" >= 0")).DeclarePostgres(_ => [Closed]);
    }

    public sealed class NamedLikeACheckOfAnotherTable : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Dossiers(modelBuilder.Function()).DeclarePostgres(_ => [Closed]);
            modelBuilder.Entity<Entry>().ToTable(t => t.HasCheckConstraint(Name, "\"DossierId\" > 0")).DeclarePostgres(pg => [pg.DeleteGuard("rc_dossiers_closed_entries")]);
        }
    }

    /// <summary>One name on two tables: each trigger is named within its own.</summary>
    public sealed class OneNameOnTwoTables : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Dossiers(modelBuilder.Function()).DeclarePostgres(_ => [Closed]);
            modelBuilder.Entity<Entry>().DeclarePostgres(pg => [pg.DeleteGuard(Name, when: x => x.Signed)]);
        }
    }

    /// <summary>A guard and an index of one name: a trigger is no relation.</summary>
    public sealed class NamedLikeAnIndex : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.BTree(x => x.Pages, name: Name), pg.DeleteGuard(Name, when: x => x.ClosedOn != null)]);
    }

    public sealed class NameTooLong : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_" + new string('a', 61))]);
    }

    public sealed class NameOfTheLongest : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_" + new string('a', 60))]);
    }

    /// <summary>Two guards that change names with each other.</summary>
    public sealed class TwoGuards : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_one", when: x => x.Locked), pg.DeleteGuard("rc_two", when: x => x.ClosedOn != null)]);
    }

    public sealed class TwoGuardsSwapped : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Dossiers(modelBuilder.Function()).DeclarePostgres(pg => [pg.DeleteGuard("rc_two", when: x => x.Locked), pg.DeleteGuard("rc_one", when: x => x.ClosedOn != null)]);
    }

    // ---- a row of HasData (#517) ----

    private static void Seeded(ModelBuilder modelBuilder, DateOnly? closedOn)
        => modelBuilder.Entity<Dossier>().HasData(new Dossier { Id = 1, ClosedOn = closedOn, Pages = 1 });

    /// <summary><see cref="OnClosedDossiers" /> with a row the guard's condition holds for.</summary>
    public sealed class WithAClosedRow : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            OnClosedDossiers.Build(modelBuilder);
            Seeded(modelBuilder, new DateOnly(2026, 12, 21));
        }
    }

    /// <summary><see cref="WithAClosedRow" /> with the row changed so that the condition does not hold.</summary>
    public sealed class WithAnOpenRow : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            OnClosedDossiers.Build(modelBuilder);
            Seeded(modelBuilder, null);
        }
    }

    /// <summary><see cref="Always" /> with a row, which that guard keeps whatever is in it.</summary>
    public sealed class AlwaysWithARow : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Always.Build(modelBuilder);
            Seeded(modelBuilder, null);
        }
    }

    // ---- a member of a JSON document ----

    /// <summary>A guard for every kind of member the dialect writes, each true where the member is there.</summary>
    public sealed class OnEveryMember : ITestModel
    {
        public static readonly IReadOnlyList<(string Guard, string Path)> Members =
        [
            .. JsonModels.EveryMember.Declared
                .Select(index => (PgIndex)index.Declaration)
                .Select(index => (index.Name!.Replace("ix_", "rc_", StringComparison.Ordinal), Path: index switch
                {
                    PgIndex.BTree tree => ((KeyTarget.Column)tree.Keys[0].Target).Path,
                    PgIndex.Gin gin    => ((KeyTarget.Column)gin.Keys[0].Target).Path,
                    _                  => throw new InvalidOperationException(index.Name),
                })),

            // A date and a time are no key and no condition of an index, since their casts are not
            // immutable. A trigger's condition takes them.
            ("rc_seen", "Prefs.Seen"), ("rc_day", "Prefs.Day"), ("rc_at", "Prefs.At"), ("rc_span", "Prefs.Span"), ("rc_stamp", "Prefs.Stamp"),

            // The document itself, and a document inside it.
            ("rc_doc", "Prefs"), ("rc_addr", "Prefs.Address"),
        ];

        public static void Build(ModelBuilder modelBuilder)
        {
            JsonModels.Bare.Build(modelBuilder.Function());
            modelBuilder.Entity<Person>().DeclarePostgresUnchecked(
                [.. Members.Select(member => new PgRowConstraint.DeleteGuard(member.Guard) { When = new Predicate(SqlTemplate.FromPlaceholders($"{{{member.Path}}} IS NOT NULL")) })]);
        }
    }

    /// <summary>The members beside each other in one lambda.</summary>
    public sealed class OnMembers : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            JsonModels.Bare.Build(modelBuilder.Function());
            modelBuilder.Entity<Person>().DeclarePostgres(pg => [pg.DeleteGuard("rc_people", when: x => x.Prefs.Rank > 3 && x.Prefs.Active && x.Name != "x")]);
        }
    }
}
