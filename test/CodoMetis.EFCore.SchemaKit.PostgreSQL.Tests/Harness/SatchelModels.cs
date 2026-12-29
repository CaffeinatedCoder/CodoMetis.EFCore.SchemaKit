using System.Collections;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// A satchel with a property of each type that is no string to C# and has a <c>||</c> of its own (issue 705), beside texts, a
/// string in a <c>jsonb</c> and a document whose members state <c>json</c> (issue 693).
/// </summary>
public sealed class Satchel
{
    public int Id { get; set; }
    public byte[] Data { get; set; } = [];
    public byte[]? MaybeData { get; set; }
    public BitArray Bits { get; set; } = new(0);
    public BitArray? MaybeBits { get; set; }
    public BitArray Four { get; set; } = new(4);
    public JsonElement Body { get; set; }
    public JsonDocument Sheet { get; set; } = JsonDocument.Parse("{}");
    public NpgsqlTsVector Words { get; set; } = NpgsqlTsVector.Empty;
    public NpgsqlTsQuery Asked { get; set; } = new NpgsqlTsQueryLexeme("a");
    public Dictionary<string, string> Pairs { get; set; } = [];
    public Dictionary<string, string>? MaybePairs { get; set; }
    public string[] Tags { get; set; } = [];
    public string Doc { get; set; } = "";
    public string? MaybeDoc { get; set; }
    public string Page { get; set; } = "";
    public string? MaybePage { get; set; }
    public string Path { get; set; } = "";

    /// <summary>A <c>character varying</c> without a length.</summary>
    public string Name { get; set; } = "";
    public string? MaybeName { get; set; }

    /// <summary>A <c>character varying(20)</c>.</summary>
    public string Short { get; set; } = "";
    public string? MaybeShort { get; set; }
    public IPAddress Ip { get; set; } = IPAddress.Loopback;
    public string Code { get; set; } = "";
    public string? Nick { get; set; }
    public int Total { get; set; }
    public int? Count { get; set; }
    public SatchelPapers Papers { get; set; } = new();
}

public sealed class SatchelPapers
{
    public string Plain { get; set; } = "";

    /// <summary>Stated <c>json</c>.</summary>
    public string J { get; set; } = "";

    /// <summary>Stated <c>jsonb</c>.</summary>
    public string K { get; set; } = "";

    /// <summary>Stated <c>json</c>.</summary>
    public string? Nj { get; set; }

    /// <summary>Stated <c>xml</c>, and read as a text.</summary>
    public string Xml { get; set; } = "";
    public SatchelSlip Slip { get; set; } = new();
    public byte[] Data { get; set; } = [];
    public BitArray Bits { get; set; } = new(0);
    public JsonElement Body { get; set; } = JsonElement.Parse("{}");

    /// <summary>Stated <c>json</c>, and read as a <c>jsonb</c> all the same.</summary>
    public JsonElement Text { get; set; } = JsonElement.Parse("{}");
}

public sealed class SatchelSlip
{
    /// <summary>Stated <c>json</c>.</summary>
    public string J { get; set; } = "";
}

/// <summary>The satchels with what is declared on them: a model for each context.</summary>
public sealed class SatchelContext(Func<PgSchema<Satchel>, IReadOnlyList<IPgDeclaration<Satchel>>> declare, string? connection = null, bool guarded = false, string stated = "json", bool saving = false, string page = "xml") : DbContext
{
    public static void Columns(ModelBuilder modelBuilder, string stated = "json", string page = "xml") => modelBuilder.Entity<Satchel>(satchel =>
    {
        satchel.ToTable("satchels").Property(x => x.Id).ValueGeneratedNever();
        satchel.Property(x => x.Bits).HasColumnType("bit varying");
        satchel.Property(x => x.MaybeBits).HasColumnType("bit varying");
        satchel.Property(x => x.Four).HasColumnType("bit(4)");
        satchel.Property(x => x.Page).HasColumnType(page);
        satchel.Property(x => x.MaybePage).HasColumnType("xml");
        satchel.Property(x => x.Name).HasColumnType("character varying");
        satchel.Property(x => x.Short).HasColumnType("character varying(20)");
        satchel.Property(x => x.MaybeShort).HasColumnType("character varying(20)");
        satchel.Property(x => x.MaybeName).HasColumnType("character varying");
        satchel.Property(x => x.Doc).HasColumnType("jsonb");
        satchel.Property(x => x.MaybeDoc).HasColumnType("jsonb");
        satchel.Property(x => x.Path).HasColumnType("ltree");
        satchel.Property(x => x.Pairs).HasColumnType("hstore");
        satchel.Property(x => x.MaybePairs).HasColumnType("hstore");
        satchel.ComplexProperty(x => x.Papers, papers =>
        {
            papers.ToJson();
            papers.Property(x => x.J).HasColumnType(stated);
            papers.Property(x => x.K).HasColumnType("jsonb");
            papers.Property(x => x.Nj).HasColumnType("json");
            papers.Property(x => x.Xml).HasColumnType("xml");
            papers.Property(x => x.Bits).HasColumnType("bit varying");
            papers.Property(x => x.Text).HasColumnType("json");
            papers.ComplexProperty(x => x.Slip, slip => slip.Property(x => x.J).HasColumnType("json"));
        });
    });

    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .ReplaceService<IModelCacheKeyFactory, PerContext>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        Columns(modelBuilder, stated, page);
        // EF Core has nothing that writes these two types into a document, and fails on them in SaveChanges.
        if (saving) modelBuilder.Entity<Satchel>().ComplexProperty(x => x.Papers, papers => papers.Ignore(x => x.Bits).Ignore(x => x.Body).Ignore(x => x.Text));
        modelBuilder.HasPostgresExtension("hstore").HasPostgresExtension("ltree");
        if (guarded) modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Satchel>().DeclarePostgres(pg => [.. declare(pg)]);
    }

    /// <summary>The statements that create all of it, the table among them.</summary>
    public List<string> Statements() => this.GetService<IMigrationsSqlGenerator>()
        .Generate(this.GetService<IMigrationsModelDiffer>().GetDifferences(null, this.Relational()), this.GetService<IDesignTimeModel>().Model).Select(command => command.CommandText.Trim()).ToList();

    /// <summary>The expression of the one key of an index, as its statement has it.</summary>
    public string Key(string name)
    {
        var statement = Statements().Single(sql => sql.Contains($"INDEX {name} ", StringComparison.Ordinal));
        return statement[(statement.IndexOf('(') + 1)..statement.LastIndexOf(')')];
    }

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}
