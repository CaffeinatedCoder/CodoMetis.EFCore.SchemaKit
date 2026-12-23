using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// A name of more than 128 in each place a statement of the package writes one, for each kind of
/// index (<c>SK1010</c>, #545), the one with a filter written inside a constant among them.
/// </summary>
[TestClass]
public sealed class NameTooLongTests
{
    private static readonly string Long = new('n', 129);

    private sealed record Names(string Index = "ix", string Table = "folders", string? Schema = null, string? Default = null, string Key = "A", string Carried = "B", string Filtered = "T");

    private static readonly (string Place, Names Names)[] Places =
    [
        ("its name", new Names(Index: Long)),
        ("its table", new Names(Table: Long)),
        ("its table's schema", new Names(Schema: Long)),
        ("the model's default schema", new Names(Default: Long)),
        ("a key's column", new Names(Key: Long)),
        ("a carried column", new Names(Carried: Long)),
        ("a column its filter reads", new Names(Filtered: Long)),
    ];

    private static readonly (string Kind, string[] Without, Func<Names, SqlServerIndex> Index)[] Kinds =
    [
        ("a clustered index", ["a carried column", "a column its filter reads"], n => new SqlServerIndex.Clustered([new SqlServerKey("A")]) { Name = n.Index }),
        ("a nonclustered index", ["a column its filter reads"], n => new SqlServerIndex.Nonclustered([new SqlServerKey("A")]) { Name = n.Index, Include = ["B"] }),
        ("an index with a filter", [], n => new SqlServerIndex.Nonclustered([new SqlServerKey("A")]) { Name = n.Index, Include = ["B"], Where = SqlServerSchema.Where<Folder>(x => x.T != null).Predicate }),
    ];

    public static IEnumerable<object[]> Cells
        => from kind in Kinds from place in Places where !kind.Without.Contains(place.Place) select new object[] { kind.Kind, place.Place };

    private static void SqlServer(DbContextOptionsBuilder<ModelOf> options) => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit());

    private static Action<ModelBuilder> Tables(Names names) => modelBuilder =>
    {
        if (names.Default is not null) modelBuilder.HasDefaultSchema(names.Default);
        var folders = modelBuilder.Entity<Folder>().ToTable(names.Table, names.Schema);
        folders.HasKey(x => x.Id).IsClustered(false);
        folders.ComplexProperty(x => x.Content, c => c.ToJson());
        folders.Property(x => x.A).HasColumnName(names.Key);
        folders.Property(x => x.B).HasColumnName(names.Carried);
        folders.Property(x => x.T).HasColumnName(names.Filtered);
    };

    /// <summary>The own model is refused with one finding, which names the name, on either side of a diff; a snapshot with it is left and gone back to.</summary>
    [TestMethod, DynamicData(nameof(Cells))]
    public void A_name_over_128_is_one_finding_wherever_a_statement_writes_it(string kind, string place)
    {
        var names = Places.Single(entry => entry.Place == place).Names;
        void Declared(ModelBuilder modelBuilder)
        {
            Tables(names)(modelBuilder);
            modelBuilder.Entity<Folder>().DeclareSqlServerUnchecked([Kinds.Single(entry => entry.Kind == kind).Index(names)]);
        }

        using var own = Leaving.Context(SqlServer, Declared);
        var differ = own.GetServiceOf<IMigrationsModelDiffer>();
        foreach (var ask in new Action[] { () => differ.GetDifferences(null, Leaving.Own(own)), () => differ.GetDifferences(Leaving.Own(own), null), () => differ.HasDifferences(null, Leaving.Own(own)) })
        {
            var finding = Assert.ThrowsExactly<SchemaValidationException>(ask).Diagnostics.Single();
            Assert.AreEqual("SK1010", finding.Id);
            Assert.AreEqual(Long, finding.Details["name"]);
        }

        using var without = Leaving.Context(SqlServer, Tables(names));
        var answers = Leaving.Ask(without, Leaving.Written(SqlServer, Declared));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
        Assert.IsTrue(answers[1].Shape.Any(sql => sql.Contains(Long, StringComparison.Ordinal)), "Down writes the name as the snapshot has it.");
    }
}
