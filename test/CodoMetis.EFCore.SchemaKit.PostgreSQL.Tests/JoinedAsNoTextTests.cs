using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A concatenation the server joins by an operator of the column's own type (issue 688, decided by the maintainer on
/// 2026-12-26): refused in a condition, which answers as C# does, and written in a key as EF Core's query has it.
/// <c>ConcatenationStoreTypeLiveTests</c> holds on the server which operands those are.
/// </summary>
[TestClass]
public sealed class JoinedAsNoTextTests
{
    private static string Refused(string storeType, Func<PgSchema<Paper>, IPgDeclaration<Paper>> declare)
    {
        // Taken where it is written: only the model knows the store type.
        _ = declare(PgSchema.For<Paper>());
        using var context = new PaperContext(storeType, pg => [declare(pg)]);
        return Assert.ThrowsExactly<NotSupportedException>(() => _ = context.Model).Message;
    }

    private static string Refused(string storeType, Expression<Func<Paper, bool>> where) => Refused(storeType, pg => pg.BTree(x => x.Id, where: where));

    /// <summary>Whatever has a condition is asked, however the condition got there.</summary>
    [TestMethod]
    public void Every_kind_with_a_condition_is_refused_when_the_model_is_built()
    {
        Expression<Func<Paper, bool>> where = x => x.Total > 1 && !(x.Doc + x.Other + x.Code == "a");

        Func<PgSchema<Paper>, IPgDeclaration<Paper>>[] kinds =
        [
            pg => pg.BTree(x => x.Id, where: where),
            pg => pg.Unique(x => x.Id, where: where),
            pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.Total, "<>"), where: where),
            pg => pg.DeleteGuard("rc", when: where),
            pg => pg.BTree(x => x.Id, where: x => x.Total > 1).AndWhere(where),
            pg => pg.BTree(x => x.Id).AndWhere(PgSchema.Where(where)),
            pg => pg.BTree(x => x.Id, where: x => x.Total > 1).AndWhereUnchecked(PgSchema.Where(where).Predicate),
        ];

        foreach (var kind in kinds)
        {
            var message = Refused("jsonb", kind);
            StringAssert.Contains(message, "not as texts: 'x.Doc' is stored as jsonb and 'x.Other' is stored as jsonb. The condition");
            StringAssert.Contains(message, "Sql.Raw<string>(\"… {Name} …\")");
        }

        // And the condition a convention's loop adds to what is declared.
        using var looped = Leaving.Context(
            options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()),
            m =>
            {
                PaperContext.Columns(m, "jsonb");
                m.Entity<Paper>().DeclarePostgres(pg => [pg.BTree(x => x.Id, name: "ix")]);
                foreach (var entity in m.Model.GetEntityTypes()) entity.Redeclare<PgIndex>(index => index.AndWhereUnchecked(PgSchema.Where(where).Predicate));
            });
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => _ = looped.Model).Message, "not as texts: 'x.Doc' is stored as jsonb");
    }

    [TestMethod]
    public void Each_operand_is_named_with_its_store_type()
    {
        StringAssert.Contains(Refused("jsonb", x => x.Doc + "-" + x.Code == "a"), "not as texts: 'x.Doc' is stored as jsonb");
        StringAssert.Contains(Refused("jsonb", x => ("a" + x.Doc).Length > 3), "'x.Doc' is stored as jsonb");
        StringAssert.Contains(Refused("ltree", x => x.Code + x.Doc + x.Other == "a"), "'x.Doc' is stored as ltree and 'x.Other' is stored as ltree");
        StringAssert.Contains(Refused("vector(3)", x => x.Doc + x.Other == "a"), "'x.Doc' is stored as vector(3) and 'x.Other' is stored as vector(3)");
        StringAssert.Contains(Refused("ext.halfvec", x => x.Doc + "[1]" == "a"), "'x.Doc' is stored as ext.halfvec");

        // One that is a text already is named too: with the first two as SQL it was coalesce("Maybe", ''), which is no jsonb (22P02).
        StringAssert.Contains(Refused("jsonb", x => x.Doc + x.Other + x.Maybe == "a"), "'x.Doc' is stored as jsonb and 'x.Other' is stored as jsonb and 'x.Maybe' is stored as jsonb.");
        StringAssert.Contains(Refused("jsonb", x => x.Doc + "-" + x.Maybe == "a"), "'x.Doc' is stored as jsonb and 'x.Maybe' is stored as jsonb.");
        StringAssert.Contains(Refused("jsonb", x => x.Doc + "-" + x.Code == "a"), "with the property's path and a cast to the database's text type");
        StringAssert.Contains(Refused("ltree", x => x.Code + (x.Maybe ?? x.Doc) == "a"), "'(x.Maybe ?? x.Doc)' is stored as ltree");
    }

    /// <summary>The same lambda is a key, SQL written by hand is a text to whoever wrote it, and a text column in front makes a text of a <c>jsonb</c>.</summary>
    [TestMethod]
    public void A_key_and_what_the_server_joins_as_texts_are_taken()
    {
        static string Condition(string storeType, Expression<Func<Paper, bool>> where)
        {
            using var context = new PaperContext(storeType, where);
            return context.Statement().Split(" WHERE ")[1];
        }

        using var key = new PaperContext("jsonb", (Expression<Func<Paper, string>>)(x => x.Doc + x.Other));
        Assert.AreEqual("({Doc} || {Other})", key.Stored());

        Assert.AreEqual("((\"Code\" || \"Doc\") || \"Other\") = 'a';", Condition("jsonb", x => x.Code + x.Doc + x.Other == "a"));
        Assert.AreEqual("((\"Doc\"::text || \"Total\") || \"Code\") = 'a';", Condition("ltree", x => x.Doc + (x.Total + x.Code) == "a"));
        Assert.AreEqual("(\"Doc\" || \"Other\") = 'a';", Condition("citext", x => x.Doc + x.Other == "a"));
        Assert.AreEqual("(coalesce((\"Doc\"::text), '') || \"Other\") = 'a';", Condition("jsonb", x => Sql.Raw<string>("{Doc}::text") + x.Other == "a"));
    }

    /// <summary>The price a key pays is what it is there for: it is the text the query has, for every such operand beside every other.</summary>
    [TestMethod]
    [DataRow("jsonb")]
    [DataRow("ltree")]
    [DataRow("vector")]
    public void A_key_is_what_EF_Cores_query_has(string storeType)
    {
        static string Plain(string sql) => sql.Replace("p.", "").Replace("(", "").Replace(")", "").Replace("COALESCE", "coalesce").Trim();

        var keys = Integration.ConcatenationStoreTypeLiveTests.JoinedAsTheQueryHas(storeType).ToList();
        Assert.IsGreaterThan(20, keys.Count);
        using var context = new PaperContext(storeType, pg => [.. keys.Select((key, i) => pg.BTree(key.InMarker(), name: $"ix_{i}"))]);

        foreach (var (key, i) in keys.Select((key, i) => (key, i)))
        {
            var query = context.Set<Paper>().Select(key).ToQueryString();
            Assert.AreEqual(Plain(query["SELECT ".Length..query.IndexOf("FROM", StringComparison.Ordinal)]), Plain(context.Stored($"ix_{i}").Replace('{', '"').Replace('}', '"')), key.ToString());
        }
    }
}
