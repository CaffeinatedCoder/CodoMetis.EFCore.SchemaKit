using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// Whether a package has measured what its database makes of a column of a store type and a C# type beside something, which its spelling
/// says (#715), through the public contract alone.
/// </summary>
[TestClass]
public sealed class IsMeasuredTests
{
    public readonly record struct Price(decimal Amount);

    public enum Kind { Low, High = 7 }

    public enum Reach { None, Near, Far = 65536 }

    public sealed class CrateDoc
    {
        public string Note { get; set; } = "";
    }

    public sealed class Crate
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string? Label { get; set; }

        /// <summary>In an alias type, which nobody knows.</summary>
        public string Zone { get; set; } = "";
        public string? Former { get; set; }

        /// <summary>In a <c>decimal</c>, by the converter EF Core has for that alone.</summary>
        public double Ratio { get; set; }

        /// <summary>In an <c>int</c>, by the converter EF Core has for it wherever it stands.</summary>
        public ushort Small { get; set; }
        public Price Price { get; set; }
        public Reach Far { get; set; }
        public Kind Kind { get; set; }
        public Kind Named { get; set; }

        /// <summary>In a <c>bigint</c>, by the converter EF Core has for that alone.</summary>
        public Kind Wide { get; set; }

        /// <summary>In an alias type.</summary>
        public bool Open { get; set; }

        /// <summary>In an <c>int</c>, as 1 and 0.</summary>
        public bool Late { get; set; }
        public CrateDoc Doc { get; set; } = new();
    }

    private static void Columns(EntityTypeBuilder<Crate> crates)
    {
        crates.Property(x => x.Zone).HasColumnType("dbo.Zone");
        crates.Property(x => x.Former).HasColumnType("dbo.Zone");
        crates.Property(x => x.Ratio).HasColumnType("decimal(9,4)");
        crates.Property(x => x.Price).HasConversion(v => v.Amount, v => new Price(v)).HasColumnType("decimal(9,2)");
        crates.Property(x => x.Named).HasConversion<string>().HasColumnType("nvarchar(20)");
        crates.Property(x => x.Wide).HasColumnType("bigint");
        crates.Property(x => x.Open).HasColumnType("dbo.Yes");
        crates.Property(x => x.Late).HasColumnType("int");
        crates.ComplexProperty(x => x.Doc, doc => doc.ToJson());
    }

    /// <summary>The probe's spelling with a word on what is measured and on an order.</summary>
    private sealed class Measuring(Func<SpelledOperand, bool> isMeasured) : SqlSpelling("SQL Server")
    {
        private static ProbeSqlServerSpelling Inner => ProbeSqlServerSpelling.Instance;

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => Inner.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => Inner.Members;
        public override IReadOnlySet<Type> LiteralTypes => Inner.LiteralTypes;
        public override string Literal(object value) => Inner.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => Inner.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Inner.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Inner.Coalesce(operands);
        public override string Condition(string value, bool negated) => Inner.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Inner.UnlessTrue(comparison);
        public override bool IsMeasured(SpelledOperand column) => isMeasured(column);
    }

    /// <summary>
    /// A spelling without a list has measured nothing, and takes what a converter cuts and an enum's value the column does not hold, as it takes a column whose type cuts (#766).
    /// One with a list has neither on it, whatever it says of the column's own pair.
    /// </summary>
    [TestMethod]
    public void A_spelling_that_says_nothing_takes_what_a_converter_cuts()
    {
        static void Cut(EntityTypeBuilder<Crate> crates)
        {
            Columns(crates);
            crates.Property(x => x.Id).HasConversion<ushort>().ValueGeneratedNever();
            crates.Property(x => x.Far).HasColumnType("smallint");
        }

        Assert.AreEqual("{Id} = 0", Bound.Where<Crate>(x => x.Id == 65536, Cut));
        StringAssert.StartsWith(Bound.Where<Crate>(x => x.Far == Reach.Far, Cut), "{Far} = ");

        var listed = new Measuring(column => column.Type == typeof(int) || column.Type == typeof(short));
        foreach (var where in new Expression<Func<Crate, bool>>[] { x => x.Id == 5, x => x.Far == Reach.Far })
            Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where(where, Cut, listed), where.ToString());
        StringAssert.StartsWith(Bound.Where<Crate>(x => x.Far == Reach.Near, Cut, listed), "{Far} = ");
    }

    /// <summary>A spelling of another package that never heard of it takes every column, and writes what it wrote.</summary>
    [TestMethod]
    public void A_spelling_that_says_nothing_takes_every_column()
    {
        Assert.AreEqual("{Zone} = 'a'", Bound.Where<Crate>(x => x.Zone == "a", Columns));
        Assert.AreEqual("{Zone} = 'a'", Bound.Where<Crate>(x => Sql.Unchecked(x.Zone == "a"), Columns));
        Assert.AreEqual("{Ratio} = 0.5", Bound.Where<Crate>(x => x.Ratio == 0.5, Columns));

        // SQLite's too, and a key that is one property is its column inside the marker.
        Assert.AreEqual(Bound.Key<CrateDoc, string>(x => x.Note + "a"), Bound.Key<CrateDoc, string>(x => Sql.Unchecked(x.Note + "a")));
        Assert.AreEqual(new KeyTarget.Column("Note"), Bound.Key<CrateDoc, string>(x => Sql.Unchecked(x.Note)));
    }

    /// <summary>The store type as the model has it, and the C# type of the values in the column.</summary>
    [TestMethod]
    public void A_spelling_is_asked_about_each_column_that_stands_beside_something()
    {
        string? nothing = null;
        (Expression<Func<Crate, bool>> Condition, (string Path, string StoreType, Type Type)[] Expected)[] rows =
        [
            (x => x.Zone == "a", [("Zone", "dbo.Zone", typeof(string))]),
            (x => x.Zone != x.Code, [("Zone", "dbo.Zone", typeof(string)), ("Code", "nvarchar(max)", typeof(string))]),
            (x => (x.Former ?? x.Zone) == "a", [("Former", "dbo.Zone", typeof(string)), ("Zone", "dbo.Zone", typeof(string))]),
            (x => x.Id + x.Zone == "1a", [("Id", "int", typeof(int)), ("Zone", "dbo.Zone", typeof(string))]),

            // What a converter writes is what the column holds: one the model states, an enum's, and the one a type always has. One that is there for
            // the store type alone may cut the value, and the property's type is asked about.
            (x => x.Price == new Price(5m), [("Price", "decimal(9,2)", typeof(decimal))]), (x => x.Price.Amount > 5m, [("Price.Amount", "decimal(9,2)", typeof(decimal))]),
            (x => x.Kind == Kind.High, [("Kind", "int", typeof(int))]), (x => x.Named == Kind.High, [("Named", "nvarchar(20)", typeof(string))]), (x => x.Small == 5, [("Small", "int", typeof(int))]),
            (x => x.Ratio == 0.1, [("Ratio", "decimal(9,4)", typeof(double))]),
            (x => x.Wide == Kind.High, [("Wide", "bigint", typeof(long))]),
            // A flag by itself is compared with what true is stored as, and with 1 on SQL Server.
            (x => x.Late, [("Late", "int", typeof(bool))]), (x => x.Open, [("Open", "dbo.Yes", typeof(bool))]), (x => !x.Open, [("Open", "dbo.Yes", typeof(bool))]),

            // A ?? of which one operand is written is that operand, and two that are no SQL by hand stand beside each other whatever else is joined.
            (x => (x.Zone ?? "a") == "b", [("Zone", "dbo.Zone", typeof(string))]), (x => (nothing ?? x.Former) == "b", [("Former", "dbo.Zone", typeof(string))]),
            (x => (x.Zone ?? "") + x.Code == "a", [("Zone", "dbo.Zone", typeof(string)), ("Code", "nvarchar(max)", typeof(string))]),
            (x => x.Zone + x.Code + Sql.Raw<string>("N''") == "a", [("Zone", "dbo.Zone", typeof(string)), ("Code", "nvarchar(max)", typeof(string))]),

            // Nothing stands beside these, or nobody judges what does.
            (x => x.Former != null, []), (x => x.Zone.Length > 5, []), (x => x.Zone == Sql.Raw<string>("SUSER_NAME()"), []), (x => (x.Zone ?? "a") != null && Sql.Raw<bool>("{Zone} = 1"), []),
            // Inside the marker, around the comparison and around the column.
            (x => x.Zone + Sql.Raw<string>("N''") == "a", []),
            (x => Sql.Unchecked(x.Price).Amount > 5m, []), (x => Sql.Unchecked(x).Zone == "a", []), (x => Sql.Unchecked(Sql.Unchecked(x.Price).Amount) > 5m, []), (x => (Sql.Unchecked(x.Zone) ?? "a") == "b", []),
            (x => Sql.Unchecked(x.Zone == "a"), []), (x => Sql.Unchecked(x.Zone) == x.Code, [("Code", "nvarchar(max)", typeof(string))]),
        ];

        foreach (var (condition, expected) in rows)
        {
            List<(string, string, Type)> asked = [];
            Bound.Where(condition, Columns, new Measuring(column =>
            {
                Assert.IsNotNull(column.StoreType);
                Assert.IsFalse(column.IsValue);
                asked.Add((column.Sql.Trim('{', '}'), column.StoreType, column.Type));
                return true;
            }));
            CollectionAssert.AreEqual(expected, asked.Distinct().ToArray(), condition.ToString());
        }
    }

    [TestMethod]
    public void A_column_that_is_not_measured_is_refused_with_the_provider_named_and_taken_in_the_marker()
    {
        var spelling = new Measuring(column => column.StoreType != "dbo.Zone");
        Assert.AreEqual(
            "'(x.Zone == \"a\")' on Crate puts something beside 'Zone', which is stored as 'dbo.Zone' and is a String in C#. SchemaKit's package for SQL Server has not measured whether the database makes of "
            + "the two what C# does. Put Sql.Unchecked(…) around that part of the lambda: the declaration then means what the same lambda means in an EF Core query on the database. Or write that part as SQL with "
            + "the property's path, Sql.Raw<T>(\"… {Zone} …\").",
            Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where<Crate>(x => x.Zone == "a" && x.Id > 1, Columns, spelling)).Message);

        // The type is the one the property has, and not what a converter makes of it.
        var none = new Measuring(_ => false);
        foreach (var (condition, said) in new (Expression<Func<Crate, bool>>, string)[]
                 { (x => x.Kind == Kind.High, "stored as 'int' and is a Kind in C#"), (x => x.Small == 5, "stored as 'int' and is a UInt16 in C#"), (x => x.Price == new Price(5m), "stored as 'decimal(9,2)' and is a Price in C#") })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where(condition, Columns, none)).Message, said);

        Assert.AreEqual("({Zone} = 'a' AND {Id} > 1)", Bound.Where<Crate>(x => Sql.Unchecked(x.Zone == "a") && x.Id > 1, Columns, spelling));
        Assert.AreEqual("{Code} = N'a'", Bound.Where<Crate>(x => x.Code == "a", Columns, spelling));
    }
}
