using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>Columns whose store types are written in capitals or by another name of the server's, and one in brackets.</summary>
public sealed class Shouted
{
    public int Id { get; set; }
    public bool Flag { get; set; }
    public long Big { get; set; }
    public short Small { get; set; }
    public byte Tiny { get; set; }
    public float Real { get; set; }
    public int Whole { get; set; }
    public string Bracketed { get; set; } = "";
}

/// <summary>
/// A value beside a column of a store type and a C# type nobody has measured on SQL Server is refused, and taken inside <c>Sql.Unchecked</c> (#715).
/// </summary>
[TestClass]
public sealed class SqlServerUncheckedTests
{
    public sealed class Typed<T>
    {
        public int Id { get; set; }
        public T C { get; set; } = default!;
    }

    private static string Create<T>(string storeType, Expression<Func<Typed<T>, bool>> where)
    {
        using var context = Leaving.Context(options => options.UseSqlServer("Server=nowhere", o => o.UseSchemaKit()), m => m.Entity<Typed<T>>(typed =>
        {
            typed.ToTable("typed").Property(x => x.C).HasColumnType(storeType);
            typed.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: where, name: "ix")]);
        }));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single();
    }

    private static string Refused<T>(string storeType, Expression<Func<Typed<T>, bool>> where) => Assert.ThrowsExactly<NotSupportedException>(() => Create(storeType, where), storeType).Message;

    /// <summary>A type is known by SQL Server's and EF Core's names for it, with any facets, but for a float of so few bits that it is a real.</summary>
    [TestMethod]
    public void A_type_is_known_by_its_own_names_with_any_facets()
    {
        foreach (var taken in new[] { "nvarchar(7)", "varchar(max)", "NVARCHAR (7)", "national character varying(9)", "char varying(9)", "[varchar](10)", "sys.nvarchar(9)", "[sys].[nvarchar](9)", "\"varchar\"(9)" }) Create<string>(taken, x => x.C == "a");
        foreach (var taken in new[] { "decimal(9,4)", "numeric(5,0)", "dec(5,1)" }) Create<decimal>(taken, x => x.C == 5m);
        Create<double>("float", x => x.C == 0.5);
        Create<double>("float(53)", x => x.C == 0.5);
        Create<DateTime>("datetime2(4)", x => x.C == new DateTime(2026, 1, 2));
        Create<int>("bigint", x => x.C == 5);

        // EF Core knows a type by its bare name alone: beside [bigint] it writes a CAST to [bigint], and beside [nvarchar](9) a text without its N.
        Assert.AreEqual(Create<long>("bigint", x => x.C == 5), Create<long>("[bigint]", x => x.C == 5));
        Assert.AreEqual(Create<string>("nvarchar(9)", x => x.C == "\u0142"), Create<string>("[nvarchar](9)", x => x.C == "\u0142"));
        StringAssert.Contains(Refused<DateTime>("[datetime]", x => x.C == new DateTime(2026, 1, 2)), "which is stored as '[datetime]' and is a DateTime");
        // And three of them by their very text: the server takes no filter with the literal it writes beside a DATETIME.
        StringAssert.Contains(Refused<DateTime>("DATETIME", x => x.C == new DateTime(2026, 1, 2)), "which is stored as 'DATETIME' and is a DateTime");
        Create<DateTime>("datetime", x => x.C == new DateTime(2026, 1, 2));
        Create<bool>("char(1)", x => x.C == true);

        foreach (var refused in new[] { "dbo.Zone", "[dbo].[varchar](10)", "sysname" }) StringAssert.Contains(Refused<string>(refused, x => x.C == "a"), $"which is stored as '{refused}' and is a String");
        StringAssert.Contains(Refused<double>("float(24)", x => x.C == 0.5), "which is stored as 'float(24)' and is a Double");
        StringAssert.Contains(Refused<int>("smallint", x => x.C == 5), "SchemaKit's package for SQL Server has not measured");
        StringAssert.Contains(Refused<double>("real", x => x.C == 0.5), "which is stored as 'real' and is a Double");
        StringAssert.Contains(Refused<int>("money", x => x.C == 5), "which is stored as 'money' and is an Int32");
    }

    /// <summary>The marker changes no form a filter takes, and lifts no other refusal.</summary>
    [TestMethod]
    public void Inside_the_marker_the_filter_is_the_one_of_the_lambda()
    {
        StringAssert.Contains(Create<string>("dbo.Zone", x => Sql.Unchecked(x.C == "a") && x.Id > 1), "WHERE ([C] = ''a'' AND [Id] > 1)");
        StringAssert.Contains(Create<string>("dbo.Zone", x => Sql.Unchecked(x.C) == "a"), "WHERE [C] = ''a''");
        Assert.AreEqual(Create<string>("nvarchar(9)", x => x.C != null && x.C == "a"), Create<string>("nvarchar(9)", x => Sql.Unchecked(x.C != null && x.C == "a")));

        foreach (var where in new Expression<Func<Typed<string>, bool>>[] { x => x.C == "a" || x.Id == 1, x => x.C.ToLower() == "a", x => "a" == x.C })
            Assert.AreEqual(
                Assert.ThrowsExactly<NotSupportedException>(() => Create("nvarchar(9)", where)).Message.Replace(where.ToString(), "", StringComparison.Ordinal),
                Assert.ThrowsExactly<NotSupportedException>(() => Create("nvarchar(9)", where.InMarker())).Message.Replace(where.InMarker().ToString(), "", StringComparison.Ordinal));
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Create<TimeSpan>("time", x => Sql.Unchecked(x.C == TimeSpan.FromDays(2)))).Message, "cannot be written as that column stores it");
    }

    // ── What is stored ──

    /// <summary>What <c>main</c> wrote into a snapshot before the list of measured pairs, at 60fd40f, for the model of <see cref="Capitals" />: as it wrote it, but for the context's name.</summary>
    private const string BeforeTheList = """"
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using Microsoft.EntityFrameworkCore.Metadata;
        using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

        #nullable disable

        namespace Scaffolded;

        [DbContext(typeof(DbContext))]
        partial class WrittenSnapshot : ModelSnapshot
        {
            protected override void BuildModel(ModelBuilder modelBuilder)
            {
        #pragma warning disable 612, 618
                modelBuilder
                    .HasAnnotation("CodoMetis:SchemaKit", "1")
                    .HasAnnotation("ProductVersion", "11.0.0")
                    .HasAnnotation("Relational:MaxIdentifierLength", 128);

                SqlServerModelBuilderExtensions.UseIdentityColumns(modelBuilder);

                modelBuilder.Entity("CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Shouted", b =>
                    {
                        var id = b.Property<int>("Id")
                            .ValueGeneratedOnAdd()
                            .HasColumnType("int");

                        SqlServerPropertyBuilderExtensions.UseIdentityColumn(id);

                        b.Property<long>("Big")
                            .HasColumnType("BIGINT");

                        b.Property<string>("Bracketed")
                            .IsRequired()
                            .HasColumnType("[nvarchar](50)");

                        b.Property<bool>("Flag")
                            .HasColumnType("BIT");

                        b.Property<float>("Real")
                            .HasColumnType("REAL");

                        b.Property<short>("Small")
                            .HasColumnType("SMALLINT");

                        b.Property<byte>("Tiny")
                            .HasColumnType("TINYINT");

                        b.Property<int>("Whole")
                            .HasColumnType("integer");

                        b.HasKey("Id");

                        b.ToTable("shouted");

                        b
                            .HasAnnotation("CodoMetis:SqlServer.Index:029b0e8dd4b55328", "{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"ix_flag\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":false,\"include\":[],\"where\":[{\"col\":\"Flag\"},\" = CAST(1 AS bit)\"],\"online\":false,\"sortInTempDb\":false}")
                            .HasAnnotation("CodoMetis:SqlServer.Index:0dc1feaa136c0212", "{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"ix_bracketed\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":false,\"include\":[],\"where\":[{\"col\":\"Bracketed\"},\" = 'abc'\"],\"online\":false,\"sortInTempDb\":false}")
                            .HasAnnotation("CodoMetis:SqlServer.Index:1d16977f63823192", "{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"ix_tiny\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":false,\"include\":[],\"where\":[{\"col\":\"Tiny\"},\" > CAST(0 AS TINYINT)\"],\"online\":false,\"sortInTempDb\":false}")
                            .HasAnnotation("CodoMetis:SqlServer.Index:48223180e102a80c", "{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"ix_whole\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":false,\"include\":[],\"where\":[{\"col\":\"Whole\"},\" > 0\"],\"online\":false,\"sortInTempDb\":false}")
                            .HasAnnotation("CodoMetis:SqlServer.Index:6baf84be7f361c4d", "{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"ix_small\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":false,\"include\":[],\"where\":[{\"col\":\"Small\"},\" > CAST(0 AS SMALLINT)\"],\"online\":false,\"sortInTempDb\":false}")
                            .HasAnnotation("CodoMetis:SqlServer.Index:6ddda49289b12fa8", "{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"ix_big\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":false,\"include\":[],\"where\":[{\"col\":\"Big\"},\" > CAST(0 AS BIGINT)\"],\"online\":false,\"sortInTempDb\":false}")
                            .HasAnnotation("CodoMetis:SqlServer.Index:b19c42aa9a471d85", "{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"ix_real\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":false,\"include\":[],\"where\":[{\"col\":\"Real\"},\" > CAST(0.5 AS real)\"],\"online\":false,\"sortInTempDb\":false}");
                    });
        #pragma warning restore 612, 618
            }
        }
        """";

    private static void Capitals(ModelBuilder modelBuilder) => modelBuilder.Entity<Shouted>(shouted =>
    {
        shouted.ToTable("shouted");
        foreach (var (property, type) in new[] { ("Flag", "BIT"), ("Big", "BIGINT"), ("Small", "SMALLINT"), ("Tiny", "TINYINT"), ("Real", "REAL"), ("Whole", "integer"), ("Bracketed", "[nvarchar](50)") }) shouted.Property(property).HasColumnType(type);
        shouted.DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.Id, where: x => x.Flag, name: "ix_flag"), ss.Nonclustered(x => x.Id, where: x => x.Big > 0, name: "ix_big"), ss.Nonclustered(x => x.Id, where: x => x.Small > 0, name: "ix_small"),
            ss.Nonclustered(x => x.Id, where: x => x.Tiny > 0, name: "ix_tiny"), ss.Nonclustered(x => x.Id, where: x => x.Real > 0.5f, name: "ix_real"), ss.Nonclustered(x => x.Id, where: x => x.Whole > 0, name: "ix_whole"),
            ss.Nonclustered(x => x.Id, where: x => x.Bracketed == "abc", name: "ix_bracketed"),
        ]);
    });

    /// <summary>
    /// A type written in capitals keeps its text, <c>CAST(0 AS BIGINT)</c>, so nothing is rebuilt for it. A text beside an <c>[nvarchar]</c> has its <c>N</c>
    /// now, by decision, and that index is dropped and created once.
    /// </summary>
    [TestMethod]
    public void A_filter_over_a_type_in_capitals_is_the_one_that_was_stored()
    {
        using var context = Leaving.Context(options => options.UseSqlServer("Server=nowhere", o => o.UseSchemaKit()), Capitals);
        var answers = Leaving.Ask(context, Snapshots.Compile(BeforeTheList));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX [ix_bracketed] ON [shouted];", "EXEC(N'CREATE NONCLUSTERED INDEX [ix_bracketed] ON [shouted] ([Id]) WHERE [Bracketed] = N''abc''');" }, answers[0].Shape.ToArray(), string.Join("\n", answers[0].Shape));
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX [ix_bracketed] ON [shouted];", "EXEC(N'CREATE NONCLUSTERED INDEX [ix_bracketed] ON [shouted] ([Id]) WHERE [Bracketed] = ''abc''');" }, answers[1].Shape.ToArray(), string.Join("\n", answers[1].Shape));
    }

    /// <summary>Every name SQL Server has for a type of its own, and none of an alias type.</summary>
    [TestMethod]
    [DataRow("integer", "int", null), DataRow("timestamp", "rowversion", null), DataRow("dec(5,1)", "decimal", "5,1"), DataRow("double precision", "float", null), DataRow("national char varying(9)", "nvarchar", "9")]
    [DataRow("[varchar](MAX)", "varchar", "max"), DataRow("sys.nvarchar( 9 )", "nvarchar", "9"), DataRow("\"XML\"", "xml", null), DataRow("dbo.Code", null, null), DataRow("[dbo].[int]", null, null)]
    public void A_type_is_read_by_every_name_the_server_has_for_it(string storeType, string? name, string? facets)
        => Assert.AreEqual(name is null ? null : (name, facets), SqlServerStoreTypes.Read(storeType));

    /// <summary>A boolean by itself is compared with 1 here, so its column is asked as beside a value that is written.</summary>
    [TestMethod]
    public void A_boolean_by_itself_is_a_value_beside_its_column()
    {
        foreach (var where in new Expression<Func<Typed<bool>, bool>>[] { x => x.C, x => !x.C, x => x.C == true }) StringAssert.Contains(Refused("dbo.Yes", where), "which is stored as 'dbo.Yes' and is a Boolean", where.ToString());
        StringAssert.Contains(Create<bool>("dbo.Yes", x => Sql.Unchecked(x.C)), "WHERE [C] = CAST(1 AS bit)");
        StringAssert.Contains(Create<bool>("bit", x => x.C), "WHERE [C] = CAST(1 AS bit)");
    }
}
