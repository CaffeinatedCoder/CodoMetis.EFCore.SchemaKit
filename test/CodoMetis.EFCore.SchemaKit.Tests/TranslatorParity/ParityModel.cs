using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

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
    public ulong?    NULong { get; set; }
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

    // An enum stored as its number and as its name, a flag stored as a letter, and a price stored as
    // cents: what a query writes through the property's mapping (issue 548).
    public ParityState  State  { get; set; }
    public ParityState? NState { get; set; }
    public ParityState  Stage  { get; set; }
    public ParityState? NStage { get; set; }
    public bool         Flag   { get; set; }
    public bool?        NFlag  { get; set; }
    public decimal      Cents  { get; set; }

    // Stored otherwise than the provider stores the C# type, with no converter: a text with a
    // length, one that is no Unicode, and a decimal with a precision of its own (issue 535).
    public string   Var   { get; set; } = "";
    public string?  NVar  { get; set; }
    public string?  NAnsi { get; set; }
    public decimal? NPrec { get; set; }
}

public enum ParityState { Open, Closed, Gone }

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

    // Stored as a number and as a letter, as the flags of the row are: operands at depth two alone.
    public bool    Flag  { get; set; }
    public bool?   NFlag { get; set; }
}

public sealed class ParityEmail
{
    public string Value { get; set; } = "";
}

internal static partial class ParityModel
{
    public const string Table = "parity_rows";

    public static void Map(EntityTypeBuilder<ParityRow> b)
    {
        b.ToTable(Table);
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.ComplexProperty(x => x.Doc, d =>
        {
            d.ToJson();
            d.Property(x => x.Flag).HasConversion<int>();
            d.Property(x => x.NFlag).HasConversion(new ValueConverter<bool, string>(v => v ? "Y" : "N", v => v == "Y"));
        });
        b.Property(x => x.Email).HasConversion(e => e.Value, v => new ParityEmail { Value = v });
        b.ComplexProperty(x => x.Place);
        b.Property(x => x.Stage).HasConversion<string>();
        b.Property(x => x.NStage).HasConversion<string>();
        b.Property(x => x.Flag).HasConversion(v => v ? "Y" : "N", v => v == "Y");
        b.Property(x => x.NFlag).HasConversion(new ValueConverter<bool, string>(v => v ? "Y" : "N", v => v == "Y"));
        b.Property(x => x.Var).HasMaxLength(50);
        b.Property(x => x.NVar).HasMaxLength(50);
        b.Property(x => x.NAnsi).IsUnicode(false);
        b.Property(x => x.NPrec).HasPrecision(18, 4);
        b.Property(x => x.Cents).HasConversion(v => (int)(v * 100), v => v / 100m);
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
