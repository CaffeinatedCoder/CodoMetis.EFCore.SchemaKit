using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A name of more than 63 bytes in each place a statement of the package writes one, for each kind
/// of object (<c>SK1010</c>, #545). PostgreSQL shortens such a name without an error, so one the
/// model is not refused for is an object under another name, or on another table.
/// </summary>
[TestClass]
public sealed class NameTooLongTests
{
    private static readonly string Long = new('n', 64);

    /// <summary>What a declared object is made of, a name each.</summary>
    private sealed record Names(
        string Object = "rc", string Table = "role_grants", string? Schema = null, string? Default = null, string Key = "GranteeId", string Condition = "RoleId", string? Function = null);

    private static readonly (string Place, Names Names)[] Places =
    [
        ("its name", new Names(Object: Long)),
        ("its table", new Names(Table: Long)),
        ("its table's schema", new Names(Schema: Long)),
        ("the model's default schema", new Names(Default: Long)),
        ("a column it has as a key", new Names(Key: Long)),
        ("a column its condition reads", new Names(Condition: Long)),
        ("the schema of the function", new Names(Function: Long)),
    ];

    private static readonly (string Kind, string[] Without, Action<ModelBuilder, Names> Declare)[] Kinds =
    [
        ("an index", ["the schema of the function"],
            (m, n) => m.Entity<RoleGrant>().DeclarePostgres(pg => [pg.BTree(x => x.GranteeId, where: x => x.RoleId > 1, name: n.Object)])),
        ("an index built concurrently", ["the schema of the function"],
            (m, n) => m.Entity<RoleGrant>().DeclarePostgres(pg => [pg.BTree(x => x.GranteeId, where: x => x.RoleId > 1, concurrently: true, name: n.Object)])),
        ("an exclusion constraint", ["the schema of the function"],
            (m, n) => m.Entity<RoleGrant>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), where: x => x.RoleId > 1, name: n.Object)])),
        ("a row guard", ["a column it has as a key"],
            (m, n) =>
            {
                m.DeclarePostgres(pg => [pg.RowConstraintFunction(schema: n.Function)]);
                m.Entity<RoleGrant>().DeclarePostgres(pg => [pg.DeleteGuard(n.Object, when: x => x.RoleId > 1, functionSchema: n.Function)]);
            }),
        ("the guards' function", ["its name", "its table", "its table's schema", "a column it has as a key", "a column its condition reads"],
            (m, n) => m.DeclarePostgres(pg => [pg.RowConstraintFunction(schema: n.Function)])),
    ];

    public static IEnumerable<object[]> Cells
        => from kind in Kinds from place in Places where !kind.Without.Contains(place.Place) select new object[] { kind.Kind, place.Place };

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static Action<ModelBuilder> Tables(Names names) => modelBuilder =>
    {
        if (names.Default is not null) modelBuilder.HasDefaultSchema(names.Default);
        var grants = modelBuilder.Entity<RoleGrant>().ToTable(names.Table, names.Schema);
        grants.Property(x => x.GranteeId).HasColumnName(names.Key);
        grants.Property(x => x.RoleId).HasColumnName(names.Condition);
    };

    /// <summary>The own model is refused with one finding, which names the name, on either side of a diff; a snapshot with it is left and gone back to.</summary>
    [TestMethod, DynamicData(nameof(Cells))]
    public void A_name_over_63_bytes_is_one_finding_wherever_a_statement_writes_it(string kind, string place)
    {
        var names = Places.Single(entry => entry.Place == place).Names;
        void Declared(ModelBuilder modelBuilder)
        {
            Tables(names)(modelBuilder);
            Kinds.Single(entry => entry.Kind == kind).Declare(modelBuilder, names);
        }

        using var own = Leaving.Context(Npgsql, Declared);
        var differ = own.GetServiceOf<IMigrationsModelDiffer>();
        foreach (var ask in new Action[] { () => differ.GetDifferences(null, Leaving.Own(own)), () => differ.GetDifferences(Leaving.Own(own), null), () => differ.HasDifferences(null, Leaving.Own(own)) })
        {
            var finding = Assert.ThrowsExactly<SchemaValidationException>(ask).Diagnostics.Single();
            Assert.AreEqual("SK1010", finding.Id);
            Assert.AreEqual(Long, finding.Details["name"]);
        }

        using var without = Leaving.Context(Npgsql, Tables(names));
        var answers = Leaving.Ask(without, Leaving.Written(Npgsql, Declared));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
        Assert.IsTrue(answers[1].Shape.Any(sql => sql.Contains(Long, StringComparison.Ordinal)), "Down writes the name as the snapshot has it.");
    }

    /// <summary>
    /// A limit of the model's own that is shorter than PostgreSQL's is held for the model's names. The
    /// one an index has while it is built beside the old one is no name of the model's, and is over
    /// it: the server keeps it, and the migration takes it away again.
    /// </summary>
    [TestMethod]
    public void The_name_an_index_is_built_under_is_not_held_to_a_shorter_limit_of_the_models()
    {
        static Action<ModelBuilder> Of(int above) => m =>
        {
            m.Model.SetMaxIdentifierLength(20);
            m.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.BTree(x => x.GranteeId, where: x => x.RoleId > above, concurrently: true, name: "ix_role_grants_open")]);
        };

        using var to = Leaving.Context(Npgsql, Of(2));
        var up = Leaving.Ask(to, Leaving.Written(Npgsql, Of(1)))[0];

        Assert.IsNull(up.Refusal);
        Assert.HasCount(3, up.Shape);
        StringAssert.StartsWith(up.Shape[0], "CREATE INDEX CONCURRENTLY ix_role_grants_open_ccnew ON ");
        Assert.AreEqual("ALTER INDEX ix_role_grants_open_ccnew RENAME TO ix_role_grants_open;", up.Shape[2]);
    }
}
