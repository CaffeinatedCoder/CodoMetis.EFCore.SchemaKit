using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>A column's collation under an expression: one that is not deterministic, and two that differ.</summary>
internal static class Group18
{
    private sealed class Tag : IRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
    }

    private static Tag[] Rows() => [new() { Code = "ab", Name = "ab" }, new() { Code = "Ab", Name = "x" }, new() { Code = "x", Name = "x" }];

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, Expression<Func<Tag, bool>> condition) => Conditions.Ask<Tag>(server, cell, (model, tag) =>
            {
                model.HasCollation("any_case", locale: "und-u-ks-level2", provider: "icu", deterministic: false);
                tag.Property(x => x.Code).UseCollation("any_case");
                tag.Property(x => x.Name).UseCollation("C");
            }, condition, Rows);

            Ask("the first cell, Replace(A, b) == bb", x => x.Code.Replace("A", "b") == "bb");
            Ask("Length of it, which asks for no equality", x => x.Code.Replace("A", "").Length == 1);
            Ask("the control, x.Code == ab", x => x.Code == "ab");
            Ask("two collations joined", x => x.Code + x.Name == "abab");
            Ask("two collations compared", x => x.Code == x.Name);
        }
    }
}
