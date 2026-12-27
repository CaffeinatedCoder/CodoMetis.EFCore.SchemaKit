using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// A text beside the member of a value object that is stored in a <c>varchar</c> or a <c>char</c> (issue 690). The package wrote
/// <c>N'open'</c>, which ranks above the column's type, and a filter takes no such constant (Msg 10611). Beside a
/// <c>string</c> property in the same column EF Core's mapping writes <c>'open'</c>.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerCodePageTextTests
{
    public readonly record struct Code(string Value)
    {
        public static bool operator ==(Code code, string text) => code.Value == text;
        public static bool operator !=(Code code, string text) => !(code == text);
    }

    public sealed class Parcel
    {
        public int Id { get; set; }
        public Code Code { get; set; }
        public string Text { get; set; } = "";
    }

    private static ModelOf Context(string storeType, Expression<Func<Parcel, bool>>? where, string? connection = null)
        => Leaving.Context(options => options.UseSqlServer(connection ?? "Server=nowhere", o => o.UseSchemaKit()), modelBuilder => modelBuilder.Entity<Parcel>(parcels =>
        {
            parcels.ToTable("Parcels").Property(x => x.Id).ValueGeneratedNever();
            parcels.Property(x => x.Code).HasConversion(v => v.Value, v => new Code(v)).HasColumnType(storeType);
            parcels.Property(x => x.Text).HasColumnType(storeType);
            if (where is not null) parcels.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: where, name: "IX_probe")]);
        }));

    private static string Create(Expression<Func<Parcel, bool>> where, string storeType)
    {
        using var context = Context(storeType, where);
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single(sql => sql.Contains("IX_probe", StringComparison.Ordinal));
    }

    private static string Where(Expression<Func<Parcel, bool>> where, string storeType = "varchar(20)")
        => Create(where, storeType) is var sql ? sql[(sql.IndexOf(" WHERE ", StringComparison.Ordinal) + 7)..^3].Replace("''", "'", StringComparison.Ordinal) : "";

    [TestMethod]
    [DataRow("varchar(20)"), DataRow("char(20)"), DataRow("varchar(max)"), DataRow("VARCHAR (20)"), DataRow("char varying(20)"), DataRow("character varying(20)"), DataRow("character(20)")]
    public void A_text_of_ASCII_is_written_without_the_N(string storeType)
    {
        Assert.AreEqual("[Code] = 'open'", Where(x => x.Code.Value == "open", storeType));
        Assert.AreEqual("[Code] <> 'it''s'", Where(x => x.Code.Value != "it's", storeType));
        Assert.AreEqual("[Code] = ''", Where(x => x.Code.Value == "", storeType));
        Assert.AreEqual(Where(x => x.Text == "open", storeType).Replace("[Text]", "[Code]"), Where(x => x.Code.Value == "open", storeType), "The text beside a string property.");
    }

    /// <summary>
    /// Without the N the letter is what the database's code page has for it, an l for ł, and the index would be one over
    /// other rows, without an error. With it the server rejects the statement.
    /// </summary>
    [TestMethod]
    public void Any_other_text_keeps_the_N()
    {
        foreach (var text in new[] { "\u0142", "stra\u00dfe", "open \u20ac", "\u00a0" })
            foreach (var storeType in new[] { "varchar(20)", "char(20)", "varchar(max)" })
                Assert.AreEqual($"[Code] = N'{text}'", Where(x => x.Code.Value == text, storeType));
    }

    /// <summary>A column of another type, and an alias type, whose base type no model says.</summary>
    [TestMethod]
    [DataRow("nvarchar(20)"), DataRow("nchar(20)"), DataRow("nvarchar(max)"), DataRow("dbo.Code")]
    public void Beside_any_other_column_the_text_is_the_one_it_was(string storeType)
        => Assert.AreEqual("[Code] = N'open'", Where(x => Sql.Unchecked(x.Code.Value == "open"), storeType));

    /// <summary>The index is created and holds the rows its lambda is true of. The premise: with the N, and for a letter that is no ASCII, the server rejects it.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DataRow("varchar(20)"), DataRow("char(4)"), DataRow("varchar(max)")]
    public void An_index_over_the_member_holds_the_rows_its_lambda_is_true_of(string storeType)
    {
        using var database = new LiveDatabase();
        using (var tables = Context(storeType, null, database.ConnectionString)) tables.Database.EnsureCreated();
        using (var context = Context(storeType, null, database.ConnectionString))
        {
            context.AddRange(new Parcel { Id = 1, Code = new Code("open") }, new Parcel { Id = 2, Code = new Code("shut") }, new Parcel { Id = 3, Code = new Code("it's") });
            context.SaveChanges();
        }

        foreach (var (where, rows) in new (Expression<Func<Parcel, bool>>, string)[] { (x => x.Code.Value == "open", "1"), (x => x.Code.Value != "open", "2 3"), (x => x.Code.Value == "it's", "3") })
        {
            database.Execute(Create(where, storeType));
            var filter = database.Column("SELECT filter_definition FROM sys.indexes WHERE name = 'IX_probe'").Single();
            Assert.AreEqual(rows, string.Join(" ", database.Column($"SELECT CAST([Id] AS varchar(9)) FROM [Parcels] WHERE {filter} ORDER BY [Id]")));
            database.Execute("DROP INDEX [IX_probe] ON [Parcels]");
        }

        Assert.AreEqual(10611, database.Refused(Create(x => x.Code.Value == "open", storeType).Replace("= ''open''", "= N''open''")));
        Assert.AreEqual(10611, database.Refused(Create(x => x.Code.Value == "\u0142", storeType)));
    }
}
