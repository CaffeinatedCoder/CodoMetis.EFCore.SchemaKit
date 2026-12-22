using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>A membership, with columns whose type, collation, default and nullability the models below change.</summary>
public sealed class Membership
{
    public int Id { get; set; }
    public string Handle { get; set; } = "";
    public string Status { get; set; } = "";
    public string Region { get; set; } = "";
    public int Kind { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public NpgsqlRange<DateOnly> Period { get; set; }
}

/// <summary>What a membership's columns are.</summary>
public interface IMembershipColumns
{
    static abstract void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships);
}

/// <summary>What is declared on the memberships.</summary>
public interface IMembershipObject
{
    static abstract IPgDeclaration<Membership> Declared { get; }
}

/// <summary>
/// The models of a column that is altered under an object (#515): one object, which reads the
/// column in one way, over the columns before the change or after it.
/// </summary>
public static class AlteredColumnModels
{
    private static readonly PgSchema<Membership> Pg = PgSchema.For<Membership>();

    /// <summary>The memberships with one object declared on them.</summary>
    public sealed class On<TObject, TColumns> : ITestModel
        where TObject : IMembershipObject
        where TColumns : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Bare<TColumns>.Build(modelBuilder);
            modelBuilder.Entity<Membership>().DeclarePostgres(_ => [TObject.Declared]);
        }
    }

    /// <summary>The memberships and nothing declared.</summary>
    public sealed class Bare<TColumns> : ITestModel
        where TColumns : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            // The extension of the type in every model, so that a migration changes a column alone.
            modelBuilder.HasPostgresExtension("citext");
            TColumns.Build(modelBuilder, modelBuilder.Entity<Membership>().ToTable("memberships"));
        }
    }

    // ── The columns ──

    /// <summary>Texts, an <c>integer</c>, and two timestamps without a time zone.</summary>
    public sealed class Plain : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            memberships.Property(x => x.StartsAt).HasColumnType("timestamp without time zone");
            memberships.Property(x => x.EndsAt).HasColumnType("timestamp without time zone");
        }
    }

    /// <summary>The status as <c>citext</c>, which compares without regard to case.</summary>
    public sealed class StatusWithoutCase : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).HasColumnType("citext");
        }
    }

    /// <summary><see cref="StatusWithoutCase" />, and EF Core gives the column another name in the same migration (#552).</summary>
    public sealed class StatusWithoutCaseRenamed : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            StatusWithoutCase.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).HasColumnName("State");
        }
    }

    /// <summary>The status as a <c>character varying(40)</c>.</summary>
    public sealed class ShortStatus : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).HasMaxLength(40);
        }
    }

    /// <summary>The status and the region each under the collation <c>C</c>.</summary>
    public sealed class CollatedC : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).UseCollation("C");
            memberships.Property(x => x.Region).UseCollation("C");
        }
    }

    /// <summary>The status and the region each under the collation <c>POSIX</c>.</summary>
    public sealed class CollatedPosix : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).UseCollation("POSIX");
            memberships.Property(x => x.Region).UseCollation("POSIX");
        }
    }

    /// <summary>The status with a default.</summary>
    public sealed class StatusWithADefault : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).HasDefaultValue("New");
        }
    }

    /// <summary>The status that may be null.</summary>
    public sealed class OptionalStatus : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).IsRequired(false);
        }
    }

    /// <summary>The status with a comment, which an altered column has no word of its own for.</summary>
    public sealed class StatusWithAComment : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Status).HasComment("As the register has it.");
        }
    }

    /// <summary>Both timestamps with a time zone.</summary>
    public sealed class InTimeZones : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            memberships.Property(x => x.StartsAt).HasColumnType("timestamp with time zone");
            memberships.Property(x => x.EndsAt).HasColumnType("timestamp with time zone");
        }
    }

    /// <summary>The kind stored as its text, which is another literal in a condition too.</summary>
    public sealed class KindAsText : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            Plain.Build(modelBuilder, memberships);
            memberships.Property(x => x.Kind).HasConversion<string>();
        }
    }

    /// <summary>The start as a <c>date</c>: PostgreSQL makes a timestamp with a time zone of it and back, and a literal of either is another one.</summary>
    public sealed class StartsOnADay : IMembershipColumns
    {
        public static void Build(ModelBuilder modelBuilder, EntityTypeBuilder<Membership> memberships)
        {
            InTimeZones.Build(modelBuilder, memberships);
            memberships.Property(x => x.StartsAt).HasColumnType("date");
        }
    }

    // ── What reads them ──

    public const string Name = "ob_membership";

    /// <summary>One membership under a handle among the active ones: the condition reads the status.</summary>
    public sealed class ActiveHandle : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.Unique([Pg.Key(x => x.Handle)], where: x => x.Status == "Active", name: Name);
    }

    /// <summary>The status is the key.</summary>
    public sealed class ByStatus : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Status, name: Name);
    }

    /// <summary>The status is a key's expression.</summary>
    public sealed class ByLowerStatus : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Status.ToLower(), name: Name);
    }

    /// <summary>A key's expression over the status that holds a value.</summary>
    public sealed class ByStatusReplaced : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Status.Replace("Active", "On"), name: Name);
    }

    /// <summary>The status and the region in one key's expression.</summary>
    public sealed class ByStatusAndRegion : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Status + x.Region, name: Name);
    }

    /// <summary>The condition compares the status with the region.</summary>
    public sealed class HandleOfOneRegion : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Handle, where: x => x.Status == x.Region, name: Name);
    }

    /// <summary>The status is carried.</summary>
    public sealed class CarryingStatus : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree([Pg.Key(x => x.Handle)], include: [x => x.Status], name: Name);
    }

    /// <summary>The status is the key, and the condition reads it.</summary>
    public sealed class ByActiveStatus : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Status, where: x => x.Status == "Active", name: Name);
    }

    /// <summary><see cref="ActiveHandle" /> with its condition as SQL written by hand, the status as a placeholder.</summary>
    public sealed class ActiveHandleInSql : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.Unique([Pg.Key(x => x.Handle)], where: x => Sql.Raw<bool>("{Status} = 'Active'"), name: Name);
    }

    /// <summary><see cref="ActiveHandleInSql" /> with the column's name in the text, which nothing here reads.</summary>
    public sealed class ActiveHandleInSqlThatNamesNoColumn : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.Unique([Pg.Key(x => x.Handle)], where: x => Sql.Raw<bool>("\"Status\" = 'Active'"), name: Name);
    }

    /// <summary>The condition compares the two timestamps.</summary>
    public sealed class StartingBeforeTheEnd : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Handle, where: x => x.StartsAt < x.EndsAt, name: Name);
    }

    /// <summary>The condition reads the kind, and the index is built without locking the table against writes.</summary>
    public sealed class OfOneKindConcurrently : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Handle, where: x => x.Kind == 1, concurrently: true, name: Name);
    }

    /// <summary>The condition compares the start with a value, and the index is built without locking the table against writes.</summary>
    public sealed class StartingLateConcurrently : IMembershipObject
    {
        private static readonly DateTime Turn = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static IPgDeclaration<Membership> Declared => Pg.BTree(x => x.Handle, where: x => x.StartsAt > Turn, concurrently: true, name: Name);
    }

    /// <summary>No two active memberships under a handle at a time: the constraint's condition reads the status.</summary>
    public sealed class ActiveHandleOverAPeriod : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared
            => Pg.Exclusion(Pg.Equal(x => x.Handle).Overlaps(x => x.Period), where: x => x.Status == "Active", name: Name);
    }

    /// <summary><see cref="ActiveHandleOverAPeriod" /> with its condition as SQL written by hand, and the column's name in the text.</summary>
    public sealed class ActiveHandleOverAPeriodInSqlThatNamesNoColumn : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared
            => Pg.Exclusion(Pg.Equal(x => x.Handle).Overlaps(x => x.Period), where: x => Sql.Raw<bool>("\"Status\" = 'Active'"), name: Name);
    }

    /// <summary>The status is an element.</summary>
    public sealed class StatusOverAPeriod : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.Exclusion(Pg.Equal(x => x.Status).Overlaps(x => x.Period), name: Name);
    }

    /// <summary>The status is in an element's expression.</summary>
    public sealed class LowerStatusOverAPeriod : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.Exclusion(Pg.Equal(x => x.Status.ToLower()).Overlaps(x => x.Period), name: Name);
    }

    /// <summary>An element's expression over the status that holds a value.</summary>
    public sealed class StatusReplacedOverAPeriod : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared
            => Pg.Exclusion(Pg.Equal(x => x.Status.Replace("Active", "On")).Overlaps(x => x.Period), name: Name);
    }

    /// <summary>The constraint's condition compares the status with the region.</summary>
    public sealed class HandleOverAPeriodOfOneRegion : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared
            => Pg.Exclusion(Pg.Equal(x => x.Handle).Overlaps(x => x.Period), where: x => x.Status == x.Region, name: Name);
    }

    /// <summary>The status and the region in one element's expression.</summary>
    public sealed class StatusAndRegionOverAPeriod : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared => Pg.Exclusion(Pg.Equal(x => x.Status + x.Region).Overlaps(x => x.Period), name: Name);
    }

    /// <summary>The constraint's condition compares the two timestamps.</summary>
    public sealed class HandleOverAPeriodStartingBeforeTheEnd : IMembershipObject
    {
        public static IPgDeclaration<Membership> Declared
            => Pg.Exclusion(Pg.Equal(x => x.Handle).Overlaps(x => x.Period), where: x => x.StartsAt < x.EndsAt, name: Name);
    }
}
