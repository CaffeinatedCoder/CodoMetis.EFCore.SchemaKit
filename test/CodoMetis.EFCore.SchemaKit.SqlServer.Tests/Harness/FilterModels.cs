using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

public enum TicketState
{
    New,
    Closed,
}

public interface IArchived
{
    DateTime? DeletedOn { get; }
}

/// <summary>The entity of the filter's tests: a column of each kind a condition reads.</summary>
public sealed class Ticket : IArchived
{
    public int Id { get; set; }
    public int QueueId { get; set; }
    public string Title { get; set; } = "";
    public string? Tag { get; set; }
    public bool Open { get; set; }
    public bool? Escalated { get; set; }
    public int Rank { get; set; }
    public int? Score { get; set; }
    public long Size { get; set; }
    public decimal Cost { get; set; }
    public DateTime? ClosedOn { get; set; }
    public TicketState State { get; set; }
    public Guid Owner { get; set; }
    public DateTime? DeletedOn { get; set; }

    /// <summary>A column the database computes, in the models that say so.</summary>
    public int Doubled { get; set; }

    /// <summary>A JSON document, in the models that map it.</summary>
    public TicketSettings Settings { get; set; } = new();
}

public sealed class TicketSettings
{
    public int Level { get; set; }
}

/// <summary>A type whose own conversion to a text makes a null of an empty one.</summary>
public readonly record struct Slip(string Text)
{
    public static implicit operator string?(Slip slip) => slip.Text.Length == 0 ? null : slip.Text;
}

/// <summary>A type whose own conversion to a text makes one of a null.</summary>
public sealed record Label(string Text)
{
    public static implicit operator string(Label? label) => label?.Text ?? "none";
}

/// <summary>A value object C# makes of a text, and a null of an empty one.</summary>
public sealed record Code(string Value)
{
    public static implicit operator Code?(string text) => text.Length == 0 ? null : new Code(text);
}

/// <summary>A value object C# makes of a text, of a null too.</summary>
public sealed record Email(string Value)
{
    public static implicit operator Email(string? text) => new(text ?? "nobody");
}

/// <summary>An entity whose columns are value objects with an operator of their own (#764).</summary>
public sealed class Parcel
{
    public int Id { get; set; }
    public int QueueId { get; set; }
    public Code? Code { get; set; }
    public Email? Mail { get; set; }
}

/// <summary>A context whose model the test hands it: one model for each context.</summary>
public sealed class TicketDb(DbContextOptions<TicketDb> options, Action<ModelBuilder> build) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);
}

/// <summary>The models of the filter's tests, each written where its test is.</summary>
internal static class Tickets
{
    public static readonly SqlServerSchema<Ticket> Ss = SqlServerSchema.For<Ticket>();

    /// <summary>The table every model has, with the lengths a key needs. The document and the computed column are left out unless a model asks.</summary>
    public static EntityTypeBuilder<Ticket> Table(ModelBuilder modelBuilder, bool document = false, bool computed = false, string table = "Tickets")
    {
        var tickets = modelBuilder.Entity<Ticket>();
        tickets.ToTable(table);
        Columns(tickets, document, computed);
        return tickets;
    }

    /// <summary>What every model says of the columns.</summary>
    public static void Columns(EntityTypeBuilder<Ticket> tickets, bool document = false, bool computed = false)
    {
        tickets.Property(x => x.Title).HasMaxLength(80);
        tickets.Property(x => x.Tag).HasMaxLength(40);
        tickets.Property(x => x.Cost).HasPrecision(18, 2);
        tickets.Property(x => x.State).HasConversion<string>().HasMaxLength(20);

        if (document) tickets.ComplexProperty(x => x.Settings, settings => settings.ToJson());
        else tickets.Ignore(x => x.Settings);

        if (computed) tickets.Property(x => x.Doubled).HasComputedColumnSql("[Rank] * 2", stored: true);
    }

    /// <summary>A context of the model <paramref name="build" /> writes, wired as a consumer wires it.</summary>
    public static TicketDb Of(Action<ModelBuilder> build, string? connection = null)
        => new(
            new DbContextOptionsBuilder<TicketDb>()
                .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit())
                .ReplaceService<IModelCacheKeyFactory, PerContext>()
                .Options,
            build);

    /// <summary>The table with these declarations on it.</summary>
    public static TicketDb Declaring(
        Func<SqlServerSchema<Ticket>, IEnumerable<ISqlServerDeclaration<Ticket>>> declare,
        Action<EntityTypeBuilder<Ticket>>? configure = null,
        string? connection = null,
        bool document = false,
        bool computed = false)
        => Of(
            modelBuilder =>
            {
                var tickets = Table(modelBuilder, document, computed);
                configure?.Invoke(tickets);
                tickets.DeclareSqlServer(declare);
            },
            connection);

    /// <summary>The table alone.</summary>
    public static TicketDb Bare(Action<EntityTypeBuilder<Ticket>>? configure = null, string? connection = null)
        => Of(
            modelBuilder =>
            {
                var tickets = Table(modelBuilder);
                configure?.Invoke(tickets);
            },
            connection);

    /// <summary>A table of value objects with one index on it, whose condition is <paramref name="where" />.</summary>
    public static TicketDb Parcels(Expression<Func<Parcel, bool>> where, string? connection = null)
        => Of(
            modelBuilder =>
            {
                var parcels = modelBuilder.Entity<Parcel>();
                parcels.ToTable("Parcels");
                parcels.Property(x => x.Code).HasConversion(code => code!.Value, value => new Code(value)).HasMaxLength(40);
                parcels.Property(x => x.Mail).HasConversion(mail => mail!.Value, value => new Email(value)).HasMaxLength(40);
                parcels.DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, where: where, name: "IX_filtered")]);
            },
            connection);

    /// <summary>What <c>migrations add</c> would scaffold to get from the one context's model to the other's.</summary>
    public static IReadOnlyList<MigrationOperation> DiffTo(this DbContext from, DbContext to)
        => to.GetService<IMigrationsModelDiffer>().GetDifferences(from.Relational(), to.Relational());

    /// <summary>What the first migration of a context's model holds.</summary>
    public static IReadOnlyList<MigrationOperation> First(this DbContext to)
        => to.GetService<IMigrationsModelDiffer>().GetDifferences(null, to.Relational());

    /// <summary>What the migration back to nothing holds: the Down of the first, with the context's own model as its source.</summary>
    public static IReadOnlyList<MigrationOperation> Last(this DbContext from)
        => from.GetService<IMigrationsModelDiffer>().GetDifferences(from.Relational(), null);

    /// <summary>
    /// The refusal of a context's own model at the diff, on either side of it: as the target of
    /// its first migration, and as the source of the way back, which is how EF Core's scaffolder
    /// asks for a Down. The two say the same.
    /// </summary>
    public static SchemaValidationException RefusedBothWays(this DbContext context)
    {
        var up = Assert.ThrowsExactly<SchemaValidationException>(() => context.First());
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => context.Last());
        Assert.AreEqual(up.Message, down.Message, "The model is refused alike on either side of the diff.");
        return up;
    }

    /// <summary>The model's one entity type, as the finalized model has it.</summary>
    public static IEntityType Entity(this TicketDb context) => context.DesignTimeModel().FindEntityType(typeof(Ticket))!;

    /// <summary>The one filtered index's statement, without the <c>EXEC</c> around it: the statement the server runs.</summary>
    public static string Unwrapped(string statement)
    {
        const string start = "EXEC(N'";
        Assert.IsTrue(statement.StartsWith(start, StringComparison.Ordinal) && statement.EndsWith("');", StringComparison.Ordinal), statement);
        return statement[start.Length..^3].Replace("''", "'", StringComparison.Ordinal);
    }

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}
