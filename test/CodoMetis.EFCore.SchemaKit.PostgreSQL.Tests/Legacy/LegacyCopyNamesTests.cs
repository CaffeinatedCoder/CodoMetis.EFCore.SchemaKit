using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Legacy5x.CopyNames;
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
        var stored = Leaving.Written(Npgsql, Crates(indexes, table, more));
        using var without = ConfirmedDrops.Context(Npgsql, Crates(null, table, more), now => Leaving.Prepared(now, stored));
        var answers = Leaving.Ask(without, stored);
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
        var stored = Leaving.Written(Npgsql, Crates("""[{"paths":["DepotId"],"unique":false,"name":"ix_crates_by_depot"}]""", "sealed"));
        using var without = ConfirmedDrops.Context(Npgsql, Crates(null, "sealed", m => m.Model.SetMaxIdentifierLength(20)), now => Leaving.Prepared(now, stored));
        var up = Leaving.Ask(without, stored)[0];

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

    /// <summary>
    /// An abstract root with one table below it. A stated name has the table's behind it there as it
    /// has in every table but the declaring type's own, however many there are, and is shortened
    /// with it; a default name is the one table's, and 5.x refused one that was too long.
    /// </summary>
    [TestMethod]
    [DataRow(nameof(Pallet), "ix_pallets_by_depot_for_the_inventory_pallets_that_were_built_~", DisplayName = "an index")]
    [DataRow(nameof(Loan), "ex_no_two_loans_of_one_unit_at_the_same_time_loans_of_tools_th~", DisplayName = "a constraint")]
    public void A_stated_name_in_the_one_table_below_an_abstract_root_is_shortened(string root, string name)
    {
        CollectionAssert.AreEqual(new[] { name }, LegacyFixture.LeavingNames(root), "what 5.6.0's own script creates");

        using var without = Leaving.Context(Npgsql, modelBuilder =>
        {
            LeavingTables.Build(modelBuilder);
            modelBuilder.Entity($"Legacy5x.Leaving.{root}").AcknowledgeLegacyDrop(name);
        });
        var answers = Leaving.Ask(without, LegacyFixture.LeavingSnapshot(root));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

        StringAssert.Contains(answers[0].Shape.Single(), $"\"{name}\";");
        Assert.IsTrue(answers[1].Shape.Any(sql => sql.Contains($" \"{name}\" ", StringComparison.Ordinal)), string.Join("\n", answers[1].Shape));
    }

    /// <summary>
    /// A hundred seeded hierarchies, each with a name the published 5.6.0 shortened: what Down
    /// creates has the name, the table and the condition 5.6.0's own script has for it, and Up drops
    /// each by that name. The hierarchies are made by one file, which the generator of the fixture
    /// compiles too, and what 5.6.0 stored is in the fixture beside what it created.
    /// </summary>
    [TestMethod]
    public void Every_object_of_a_hierarchy_has_the_name_5x_gave_it()
    {
        var lines = File.ReadAllLines(LegacyFixture.CopyNames);
        Assert.HasCount(100, lines);

        List<string> wrong = [];
        var underAnAbstractRoot = 0;
        foreach (var line in lines)
        {
            var written = JsonDocument.Parse(line).RootElement;
            var number = written.GetProperty("number").GetInt32();
            Hierarchies model = new(number);
            wrong.AddRange(Differences($"{number}", model, written));

            if (model.HasOneTableBelowTheAbstractRoot && CreatedBy5x(written).Any(name => name.Contains('~', StringComparison.Ordinal))) underAnAbstractRoot++;
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} differences:\n{string.Join("\n", wrong.Take(20))}");
        Assert.IsGreaterThan(20, underAnAbstractRoot, "The shape every hierarchy of the other fixtures lacks.");
    }

    /// <summary>
    /// Two stated names of 63 bytes that differ in the last letter, on a root with two tables below
    /// it: the four copies are cut to one name, and only 5.x's order, by the table and then by the
    /// name in full, says which of them is <c>~2</c> (#663). In another order every name is still in
    /// the database, and a drop takes the index of the other table. No seeded hierarchy has two such
    /// names. In two schemas the copies of each are told apart by themselves, so the order of the
    /// schemas shows in no name.
    /// </summary>
    [TestMethod]
    public void Copies_that_are_cut_to_one_name_are_told_apart_in_the_order_of_their_tables()
    {
        var lines = File.ReadAllLines(LegacyFixture.OrderedCopyNames).Select(line => JsonDocument.Parse(line).RootElement).ToList();
        CollectionAssert.AreEqual(Hierarchies.ToldApartByOrder.Select(each => each.Name).ToList(), lines.Select(line => line.GetProperty("name").GetString()).ToList());

        // What 5.6.0 wrote for the first, so that the order can be read here.
        CollectionAssert.AreEqual(
            new[]
            {
                $"{Stated}_sha on crates, 1001", $"{Stated}_shb on crates, 1000",
                $"{Stated}_sh~ on aa, 1001", $"{Stated}_s~1 on aa, 1000", $"{Stated}_s~2 on bb, 1001", $"{Stated}_s~3 on bb, 1000",
            },
            CreatedBy5x(lines[0]));

        var wrong = Hierarchies.ToldApartByOrder.Zip(lines).SelectMany(each => Differences(each.First.Name, each.First.Model, each.Second)).ToList();
        Assert.IsEmpty(wrong, $"{wrong.Count} differences:\n{string.Join("\n", wrong)}");
    }

    private static List<string> CreatedBy5x(JsonElement written) => [.. written.GetProperty("created").EnumerateArray().Select(name => name.GetString()!)];

    // What Down creates and Up drops of a line of the fixture, held to what 5.6.0's script created.
    private static List<string> Differences(string which, Hierarchies model, JsonElement written)
    {
        var expected = CreatedBy5x(written);
        var snapshot = Leaving.Written(Npgsql, modelBuilder =>
        {
            model.Tables(modelBuilder);
            modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
            foreach (var stored in written.GetProperty("stored").EnumerateArray())
                modelBuilder.Entity($"Legacy5x.CopyNames.{stored[0].GetString()}").HasAnnotation(stored[1].GetString()!, stored[2].GetString());
        });
        using var without = ConfirmedDrops.Context(Npgsql, model.Tables, now => Leaving.Prepared(now, snapshot));
        var answers = Leaving.Ask(without, snapshot);

        if (answers.FirstOrDefault(answer => answer.Refusal is not null) is { } refused)
            return [$"{which}, {refused.Way}: {refused.Refusal!.Message}"];

        List<string> wrong = [];
        var created = Hierarchies.Created(answers[1].Shape);
        if (!expected.SequenceEqual(created))
            wrong.Add($"{which}, 5.6.0:\n  {string.Join("\n  ", expected.Except(created))}\nhere:\n  {string.Join("\n  ", created.Except(expected))}");

        foreach (var name in expected.Select(entry => entry[..entry.IndexOf(" on ", StringComparison.Ordinal)]).Distinct())
            if (!answers[0].Shape.Any(sql => sql.Replace("\"", "").Replace(".", " ").EndsWith($" {name};", StringComparison.Ordinal)))
                wrong.Add($"{which}: Up drops nothing named {name}");

        return wrong;
    }
}
