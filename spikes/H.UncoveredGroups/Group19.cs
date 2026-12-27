using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>A database in another collation or encoding, beside a value.</summary>
internal static class Group19
{
    private sealed class City : IRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private static City[] Rows() => [new() { Name = "ł" }, new() { Name = "l" }, new() { Name = "x" }];

    public static void Run()
    {
        // A varchar column takes its code page from the database.
        foreach (var collation in new[] { "Polish_CI_AS", "SQL_Latin1_General_CP1_CI_AS", "Latin1_General_100_CI_AS_SC_UTF8" })
        {
            Conditions.Ask<City>(Server.MsSql, $"{collation}, varchar == ł", (_, city) => city.Property(x => x.Name).HasColumnType("varchar(50)"), x => x.Name == "ł", Rows, database: $"COLLATE {collation}");
            Conditions.Ask<City>(Server.MsSql, $"{collation}, varchar == l", (_, city) => city.Property(x => x.Name).HasColumnType("varchar(50)"), x => x.Name == "l", Rows, database: $"COLLATE {collation}");
        }

        // The column's own collation has the letter and the database's has not: the literal is the database's.
        foreach (var letter in new[] { "ł", "l" })
            Conditions.Ask<City>(Server.MsSql, $"SQL_Latin1_General_CP1_CI_AS, a varchar column in Polish_CI_AS == {letter}",
                (_, city) => city.Property(x => x.Name).HasColumnType("varchar(50)").UseCollation("Polish_CI_AS"), x => x.Name == letter, Rows, database: "COLLATE SQL_Latin1_General_CP1_CI_AS");
        Conditions.Ask<City>(Server.MsSql, "SQL_Latin1_General_CP1_CI_AS, an nvarchar column == ł", (_, city) => city.Property(x => x.Name).HasMaxLength(50), x => x.Name == "ł", Rows, database: "COLLATE SQL_Latin1_General_CP1_CI_AS");

        foreach (var server in Server.Postgres)
        foreach (var encoding in new[] { "LATIN2", "LATIN1", "SQL_ASCII" })
        {
            var options = $"TEMPLATE template0 ENCODING '{encoding}' LOCALE 'C'";
            Conditions.Ask<City>(server, $"{encoding}, x.Name == ł", (_, _) => { }, x => x.Name == "ł", () => encoding == "LATIN1" ? [new() { Name = "l" }] : Rows(), database: options);
            Conditions.Ask<City>(server, $"{encoding}, x.Name.Length == 1", (_, _) => { }, x => x.Name.Length == 1, () => encoding == "LATIN1" ? [new() { Name = "é" }] : Rows(), database: options, slots: [Slot.Guard]);
        }
    }
}
