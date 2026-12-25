using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

// Compiled twice, as LeavingTypes.cs is: by the consumer of the published 5.6.0, which writes the
// names it gave (../ScaffoldedCopyNames), and by the tests. Nothing here is 5.x's.
namespace Legacy5x.CopyNames;

public abstract class Box
{
    public int Id { get; set; }
    public int DepotId { get; set; }
    public string? Label { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
}

public class Carton : Box
{
    public int Layers { get; set; }
}

public class Tray : Carton
{
    public int Rim { get; set; }
}

public class Bin
{
    public int Id { get; set; }
    public int DepotId { get; set; }
    public string? Label { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
}

public class SteelBin : Bin
{
    public int Gauge { get; set; }
}

public class WoodBin : Bin
{
    public int Grain { get; set; }
}

/// <summary>What 5.x is asked to declare: on which type, under which name if one is stated, and a number its condition is told by.</summary>
public sealed record Declared(string On, string? Name, int Keys, bool IsConstraint, int Mark);

/// <summary>
/// Two TPC hierarchies, one below an abstract root and one below a root with a table, made of a
/// number: which types there are, how long their tables' names are and in which schemas they are,
/// an index of EF Core's own, and up to five declarations whose names get too long in some table.
/// </summary>
public sealed class Hierarchies
{
    private const string Mark = "\"DepotId\" > ";

    private readonly string?[] _schemas;
    private readonly string[] _tables;
    private readonly bool _boxes, _trays, _bins, _steel, _wood, _nativeOnCartons, _nativeOnSteel;
    private ulong _state;

    public IReadOnlyList<Declared> Declarations { get; }

    public Hierarchies(int number)
    {
        // A generator of its own: the same numbers on every runtime.
        _state = (ulong)number * 0x9E3779B97F4A7C15 + 1;

        var stem = Next(4) == 0 ? "ящики_опечатанные_" : "crates_that_were_sealed_by_customs_before_";
        _tables = [.. "abcde".Select(tail => Next(3) switch { 0 => $"{tail}", 1 => stem + tail, _ => $"{stem}departure{tail}" })];
        _schemas = [.. Enumerable.Range(0, 3).Select(_ => Next(3) == 0 ? "s1" : null)];
        _boxes = Next(4) != 0;
        _bins = !_boxes || Next(3) != 0;
        _trays = Next(2) == 0;
        _steel = Next(4) != 0;
        _wood = Next(2) == 0;
        _nativeOnCartons = Next(3) == 0;
        _nativeOnSteel = Next(3) == 0;

        string[] names =
        [
            "ix_crates_by_depot", "ix_crates_by_depot_for_the_inventory", "ix_crates_by_depot_for_the_inventorY", "индекс_по_складу_для_ящиков",
            "ix_crates_by_depot_for_the_inventory_of_the_whole_warehouse_a", "ix_crates_by_depot_for_the_inventory_of_the_whole_warehouse_b",
        ];
        Declarations =
        [
            .. Enumerable.Range(0, 1 + Next(5)).Select(at =>
            {
                var on = _boxes && (!_bins || Next(2) == 0) ? Next(3) == 0 ? nameof(Carton) : nameof(Box) : nameof(Bin);
                var name = Next(3) == 0 ? null : names[Next(names.Length)] + (Next(3) == 0 ? $"{at}" : "");
                return new Declared(on, name, Next(3), Next(3) == 0, 1000 + at);
            }),
        ];
    }

    // The root with the table "crates" and two derived types with a table each, and two stated names
    // of 63 bytes that differ in the last letter: all four copies are cut to one name.
    private Hierarchies((string? Schema, string Table) steel, (string? Schema, string Table) wood, bool areConstraints)
    {
        const string stated = "ix_crates_by_depot_for_the_inventory_of_the_whole_warehouse_sh";
        _tables = ["", "", "crates", steel.Table, wood.Table];
        _schemas = [steel.Schema, wood.Schema, null];
        _bins = _steel = _wood = true;
        // The later name first: neither the order of the declarations nor that of the types is the names' or the tables'.
        Declarations = [new(nameof(Bin), stated + "b", 0, areConstraints, 1000), new(nameof(Bin), stated + "a", 0, areConstraints, 1001)];
    }

    /// <summary>
    /// The hierarchies in which only an order says which copy has which name (CodoMetis.EFCore.SchemaKit#663),
    /// each with what it is called in the fixture. The seeded ones have no two stated names that are cut to one.
    /// </summary>
    public static IReadOnlyList<(string Name, Hierarchies Model)> ToldApartByOrder { get; } =
    [
        .. from areConstraints in new[] { false, true }
           from tables in new ((string? Schema, string Table) Steel, (string? Schema, string Table) Wood)[]
           {
               ((null, "aa"), (null, "bb")), ((null, "bb"), (null, "aa")),
               (("s1", "aa"), ("s1", "bb")), (("s1", "bb"), ("s2", "aa")), (("s2", "aa"), ("s1", "bb")), (("s1", "bb"), (null, "aa")),
           }
           select ($"{(areConstraints ? "constraints" : "indexes")} on {Of(tables.Steel)} and {Of(tables.Wood)}", new Hierarchies(tables.Steel, tables.Wood, areConstraints)),
    ];

    private static string Of((string? Schema, string Table) table) => table.Schema is null ? table.Table : $"{table.Schema}.{table.Table}";

    public bool HasOneTableBelowTheAbstractRoot => _boxes && !_trays;

    private int Next(int below)
    {
        _state = _state * 6364136223846793005 + 1442695040888963407;
        return (int)((_state >> 33) % (ulong)below);
    }

    public static string Condition(Declared declared) => Mark + declared.Mark;

    public void Tables(ModelBuilder modelBuilder)
    {
        if (_boxes)
        {
            modelBuilder.Entity<Box>().UseTpcMappingStrategy();
            modelBuilder.Entity<Carton>().ToTable(_tables[0], _schemas[0]);
            if (_trays) modelBuilder.Entity<Tray>().ToTable(_tables[1], _schemas[1]);
            if (_nativeOnCartons) modelBuilder.Entity<Carton>().HasIndex(x => new { x.DepotId, x.Layers });
        }

        if (!_bins) return;

        modelBuilder.Entity<Bin>().UseTpcMappingStrategy().ToTable(_tables[2], _schemas[2]);
        if (_steel) modelBuilder.Entity<SteelBin>().ToTable(_tables[3], _schemas[0]);
        if (_wood) modelBuilder.Entity<WoodBin>().ToTable(_tables[4], _schemas[1]);
        if (_steel && _nativeOnSteel) modelBuilder.Entity<SteelBin>().HasIndex(x => new { x.DepotId, x.Gauge });
    }

    /// <summary>The name each statement gives the object it creates, with its table and the number of its declaration, in a fixed order.</summary>
    public static IReadOnlyList<string> Created(IEnumerable<string> statements)
    {
        List<string> created = [];
        foreach (var statement in statements)
        {
            var mark = Regex.Match(statement, Regex.Escape(Mark) + @"(\d+)");
            if (!mark.Success) continue;

            const string name = @"(?:""[^""]+""|\w+)";
            var index = Regex.Match(statement, $@"CREATE INDEX (?<name>{name}) ON (?<table>{name}(?:\.{name})?)");
            var made = index.Success ? index : Regex.Match(statement, $@"ALTER TABLE (?<table>{name}(?:\.{name})?) ADD CONSTRAINT (?<name>{name})");
            if (!made.Success) throw new InvalidOperationException($"A statement of a form nobody expects: {statement}");
            created.Add($"{made.Groups["name"].Value} on {made.Groups["table"].Value}, {mark.Groups[1].Value}".Replace("\"", ""));
        }

        return [.. created.Order(StringComparer.Ordinal)];
    }
}
