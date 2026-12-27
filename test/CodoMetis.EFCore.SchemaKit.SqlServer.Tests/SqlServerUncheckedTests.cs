using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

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
}
