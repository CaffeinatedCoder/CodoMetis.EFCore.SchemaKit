using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

// The entity every sweep row is written against. Public, because the rows are C# compiled at run
// time by Roslyn, so the lambdas have the exact shapes the C# compiler gives them (a char operand
// promoted to int, a lifted comparison, string.Concat for +), which a hand-built expression tree
// would only imitate.
//
// One property per operand shape the translator has to handle: each scalar type a filter may compare
// non-nullable and nullable, the same set inside a ToJson() document, a value object mapped
// through a converter, whose member the core resolves to the converted column, and a struct that
// can be null, whose member is read through the nullable's value.

public sealed class ParityRow
{
    public int      Id    { get; set; }
    public string   Str   { get; set; } = "";
    public string   Str2  { get; set; } = "";
    public int      Int   { get; set; }
    public long     Long  { get; set; }
    public short    Short { get; set; }
    public byte     Byte  { get; set; }
    public decimal  Dec   { get; set; }
    public double   Dbl   { get; set; }
    public float    Flt   { get; set; }
    public bool     Bool  { get; set; }
    public char     Chr   { get; set; }
    public Guid     Guid  { get; set; }
    public DateTime Date  { get; set; }

    // The other sources of the conversions the translator leaves out (SilentConversions).
    public sbyte    SByte  { get; set; }
    public ushort   UShort { get; set; }
    public uint     UInt   { get; set; }

    public string?   NStr   { get; set; }
    public string?   NStr2  { get; set; }
    public int?      NInt   { get; set; }
    public long?     NLong  { get; set; }
    public short?    NShort { get; set; }
    public byte?     NByte  { get; set; }
    public decimal?  NDec   { get; set; }
    public double?   NDbl   { get; set; }
    public float?    NFlt   { get; set; }
    public bool?     NBool  { get; set; }
    public char?     NChr   { get; set; }
    public Guid?     NGuid  { get; set; }
    public DateTime? NDate  { get; set; }

    public ParityDoc   Doc   { get; set; } = new();
    public ParityEmail Email { get; set; } = new();

    // A struct that can be null, which EF Core maps as a complex property. A lambda reads its
    // member through Nullable<T>.Value, which is no property of the model (issues 261 and 270).
    public ParityPlace? Place { get; set; }
}

public struct ParityPlace
{
    public string City { get; set; }
}

public sealed class ParityDoc
{
    public string   Str   { get; set; } = "";
    public int      Int   { get; set; }
    public long     Long  { get; set; }
    public short    Short { get; set; }
    public decimal  Dec   { get; set; }
    public double   Dbl   { get; set; }
    public bool     Bool  { get; set; }
    public char     Chr   { get; set; }
    public Guid     Guid  { get; set; }
    public DateTime Date  { get; set; }

    public string? NStr  { get; set; }
    public int?    NInt  { get; set; }
    public bool?   NBool { get; set; }
}

public sealed class ParityEmail
{
    public string Value { get; set; } = "";
}

internal static class ParityModel
{
    public const string Table = "parity_rows";

    /// <summary>
    /// With SchemaKit wired as a consumer of the PostgreSQL package wires it, which is what gives
    /// the context a resolver, and the dialect that writes a member of a JSON document.
    /// </summary>
    public static DbContextOptions<ParityQueryContext> Options(string connection)
        => new DbContextOptionsBuilder<ParityQueryContext>()
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection, o => CodoMetis.EFCore.SchemaKit.PostgreSQL.SchemaKitNpgsqlDbContextOptionsBuilderExtensions.UseSchemaKit(o))
            .Options;

    public static void Map(EntityTypeBuilder<ParityRow> b)
    {
        b.ToTable(Table);
        b.HasKey(x => x.Id);
        b.ComplexProperty(x => x.Doc, d => d.ToJson());
        b.Property(x => x.Email).HasConversion(e => e.Value, v => new ParityEmail { Value = v });
        b.ComplexProperty(x => x.Place);
    }
}

/// <summary>
/// The model of both sides: EF Core's queries are written against it, and the kernel's resolver
/// resolves the translator's templates against it.
/// </summary>
internal sealed class ParityQueryContext(DbContextOptions<ParityQueryContext> options) : DbContext(options)
{
    public DbSet<ParityRow> Rows => Set<ParityRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<ParityRow>(ParityModel.Map);
}
