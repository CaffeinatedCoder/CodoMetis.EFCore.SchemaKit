using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Legacy5x.Leaving;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// The names 5.x gave the copies of an index in the tables of a TPC hierarchy, where a name was
/// longer than PostgreSQL keeps (#545): cut and marked <c>~</c>, then <c>~1</c> and <c>~2</c> where
/// that is taken. Each expected name is the one the published 5.6.0 wrote for the same model.
/// </summary>
[TestClass]
public sealed class LegacyCopyNamesTests
{
    private const string Sealed = "crates_that_were_sealed_by_customs_before_departure";
    private const string Stated = "ix_crates_by_depot_for_the_inventory_of_the_whole_warehouse";

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static Action<ModelBuilder> Crates(string? indexes, string table = Sealed, Action<ModelBuilder>? more = null) => modelBuilder =>
    {
        modelBuilder.Entity<Crate>().UseTpcMappingStrategy().ToTable("crates");
        modelBuilder.Entity<SealedCrate>().ToTable(table);
        more?.Invoke(modelBuilder);
        if (indexes is null) return;

        modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
        modelBuilder.Entity<Crate>().HasAnnotation("CustomIndex:CompositeIndexes", indexes);
    };

    /// <summary>What Up drops of the derived type's table, and that Down creates it by the same names.</summary>
    private static void Dropped(string indexes, string[] expected, string table = Sealed, Action<ModelBuilder>? more = null)
    {
        using var without = Leaving.Context(Npgsql, Crates(null, table, more));
        var answers = Leaving.Ask(without, Leaving.Written(Npgsql, Crates(indexes, table, more)));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

        var dropped = answers[0].Shape.Select(sql => sql["DROP INDEX ".Length..].TrimEnd(';').Trim('"')).Where(name => name.Contains('~', StringComparison.Ordinal)).ToList();
        CollectionAssert.AreEquivalent(expected, dropped, string.Join("\n", answers[0].Shape));
        foreach (var name in expected) Assert.IsTrue(answers[1].Shape.Any(sql => sql.StartsWith($"CREATE INDEX \"{name}\" ON ", StringComparison.Ordinal)), name);
    }

    /// <summary>Two stated names that are cut to one: the first by its name in full keeps it, whatever the order they were declared in.</summary>
    [TestMethod]
    public void Two_names_cut_to_one_are_told_apart_as_5x_told_them()
    {
        const string indexes = $$"""
            [{"paths":["DepotId"],"unique":false,"filter":"\u0022DepotId\u0022 \u003E 1","name":"{{Stated}}_shb"},
             {"paths":["DepotId"],"unique":false,"filter":"\u0022DepotId\u0022 \u003E 2","name":"{{Stated}}_sha"}]
            """;

        Dropped(indexes, [$"{Stated}_sh~", $"{Stated}_s~1"]);

        using var without = Leaving.Context(Npgsql, Crates(null));
        var down = Leaving.Ask(without, Leaving.Written(Npgsql, Crates(indexes)))[1].Shape;
        StringAssert.EndsWith(down.Single(sql => sql.Contains("_sh~", StringComparison.Ordinal)), "> 2;");
        StringAssert.EndsWith(down.Single(sql => sql.Contains("_s~1", StringComparison.Ordinal)), "> 1;");
    }

    /// <summary>An index of EF Core's own, which it shortened by the same rule, has the first.</summary>
    [TestMethod]
    public void A_name_EF_Core_has_is_not_taken()
        => Dropped(
            """[{"paths":["DepotId","Label"],"unique":false},{"paths":["DepotId","Id"],"unique":false}]""",
            [$"IX_{Sealed}_DepotI~1", $"IX_{Sealed}_DepotI~2"],
            more: m => m.Entity<SealedCrate>().Property<int>("SealNo").Metadata.DeclaringType.ContainingEntityType.AddIndex(
                [m.Entity<SealedCrate>().Property<int>("DepotId").Metadata, m.Entity<SealedCrate>().Property<int>("SealNo").Metadata]));

    /// <summary>PostgreSQL counts bytes, and a name is cut at a whole letter.</summary>
    [TestMethod]
    public void A_name_is_cut_by_its_bytes()
        => Dropped(
            """[{"paths":["DepotId"],"unique":false,"name":"ix_crates_by_depot_for_the_inventory_of"}]""",
            ["ix_crates_by_depot_for_the_inventory_of_запечатанны~"], table: "запечатанные");

    /// <summary>
    /// The limit is the snapshot's, which 5.x held its names to, and not the one the own model
    /// states since: with that, names would be cut that 5.x left as they are.
    /// </summary>
    [TestMethod]
    public void A_shorter_limit_of_the_own_model_cuts_no_name()
    {
        using var without = Leaving.Context(Npgsql, Crates(null, "sealed", m => m.Model.SetMaxIdentifierLength(20)));
        var up = Leaving.Ask(without, Leaving.Written(Npgsql, Crates("""[{"paths":["DepotId"],"unique":false,"name":"ix_crates_by_depot"}]""", "sealed")))[0];

        CollectionAssert.AreEquivalent(new[] { "DROP INDEX ix_crates_by_depot;", "DROP INDEX ix_crates_by_depot_sealed;" }, up.Shape.ToList());
    }

    /// <summary>EF Core renames the derived type's table in the same migration: the index is found by the name it has, and declared here under another it is renamed.</summary>
    [TestMethod]
    public void A_shortened_copy_follows_a_renamed_table()
    {
        using var renamed = Leaving.Context(Npgsql, m =>
        {
            Crates(null, "sealed")(m);
            m.Entity<Crate>().DeclarePostgres(pg => [pg.BTree(x => x.DepotId, name: "ix_depot")]);
        });
        var answers = Leaving.Ask(renamed, Leaving.Written(Npgsql, Crates($$"""[{"paths":["DepotId"],"unique":false,"name":"{{Stated}}"}]""")));

        CollectionAssert.IsSubsetOf(
            new[] { $"ALTER INDEX \"{Stated}_cr~\" RENAME TO ix_depot_sealed;", $"ALTER INDEX {Stated} RENAME TO ix_depot;" }, answers[0].Shape.ToList(), string.Join("\n", answers[0].Shape));
        CollectionAssert.Contains(answers[1].Shape.ToList(), $"ALTER INDEX ix_depot_sealed RENAME TO \"{Stated}_cr~\";", string.Join("\n", answers[1].Shape));
    }
}
