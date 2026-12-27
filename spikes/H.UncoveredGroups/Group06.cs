using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>A string method over a column that is no text.</summary>
internal static class Group06
{
    private sealed class Part : IRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Handle { get; set; } = "";
    }

    private static Part[] Rows() =>
    [
        new() { Code = "abc", Handle = "ABC" },
        new() { Code = "abcde", Handle = "abc" },
        new() { Code = "ABC", Handle = "xyz" },
    ];

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, Expression<Func<Part, bool>> condition) => Conditions.Ask<Part>(server, cell, (_, part) =>
            {
                part.Property(x => x.Code).HasColumnType("character(5)");
                part.Property(x => x.Handle).HasColumnType("citext");
            }, condition, Rows, new Setup(model => model.HasPostgresExtension("citext")));

            Ask("character(5).Length == 5", x => x.Code.Length == 5);
            Ask("character(5).Length == 3", x => x.Code.Length == 3);
            Ask("character(5).ToUpper() == 'ABC  '", x => x.Code.ToUpper() == "ABC  ");
            Ask("character(5).Trim() == 'abc'", x => x.Code.Trim() == "abc");
            Ask("character(5).Substring(3) == '  '", x => x.Code.Substring(3) == "  ");
            Ask("character(5).Replace(' ', '-') == 'abc--'", x => x.Code.Replace(" ", "-") == "abc--");
            Ask("character(5) + '!' == 'abc  !'", x => x.Code + "!" == "abc  !");
            Ask("citext.Replace(a, z) == zbc", x => x.Handle.Replace("a", "z") == "zbc");
            Ask("citext.Replace(a, z) == ABC", x => x.Handle.Replace("a", "z") == "ABC");
            Ask("citext.ToLower() == abc", x => x.Handle.ToLower() == "abc");
            Ask("citext.ToUpper() == abc", x => x.Handle.ToUpper() == "abc");
            Ask("citext.Trim() == abc", x => x.Handle.Trim() == "abc");
            Ask("citext.Substring(0, 2) == ab", x => x.Handle.Substring(0, 2) == "ab");
            Ask("citext.Length == 3", x => x.Handle.Length == 3);
        }

        Conditions.Ask<Part>(Server.MsSql, "char(5).Length == 5", (_, part) => part.Property(x => x.Code).HasColumnType("char(5)"), Taken(x => x.Code.Length == 5), Rows);
    }

    // SQL Server's analyzer refuses this lambda where it is written; hidden from it, the factory does.
    private static Expression<Func<Part, bool>> Taken(Expression<Func<Part, bool>> condition) => condition;
}
