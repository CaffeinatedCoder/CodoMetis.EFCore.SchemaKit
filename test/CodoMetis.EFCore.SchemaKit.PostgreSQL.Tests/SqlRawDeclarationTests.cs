using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// SQL written by hand in a lambda, <see cref="Sql.Raw{T}" /> (issue 220), as a consumer declares
/// it: what is stored, what the migration holds, and that it is the object the contract's own
/// template makes, which is what a 5.x snapshot is read into. Whether the statements do what
/// they say is <see cref="Integration.SqlRawLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlRawDeclarationTests
{
    private static List<string> Stored<TModel>(string owner) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return [.. context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(RoleGrant))!.GetAnnotations()
            .Where(a => a.Name.StartsWith($"CodoMetis:{owner}:", StringComparison.Ordinal))
            .Select(a => $"{a.Name} = {a.Value}")];
    }

    /// <summary>
    /// The stored form is a file format. SQL written by hand is <c>raw</c>, also as a part of a
    /// lambda, where the package's own text around it stays text.
    /// </summary>
    [TestMethod]
    public void The_stored_form_keeps_what_was_written_by_hand_apart()
    {
        var stored = Stored<SqlRawModels.Mixed>("Pg.Index").Single();

        StringAssert.EndsWith(
            stored,
            """ = {"$kind":"btree","v":3,"r":1,"name":"ix_role_grant_mixed","keys":[{"sql":[{"raw":"upper("},{"col":"Note"},{"raw":")"}],"desc":true},{"column":"RoleId","desc":false}],"include":[],"where":["(",{"col":"GranteeId"}," > 0 AND (",{"col":"RoleId"},{"raw":" % 2 = 0 OR "},{"col":"Note"},{"raw":" ~ '^x'"},"))"],"concurrently":false}""");
    }

    [TestMethod]
    public void The_SQL_reaches_the_statement_as_written()
        => CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_role_grant_mixed ON role_grants ((upper("Note")) DESC, "RoleId") WHERE ("GranteeId" > 0 AND ("RoleId" % 2 = 0 OR "Note" ~ '^x'));""" },
            Contexts.Diff<Models.Bare, SqlRawModels.Mixed>().Shape());

    /// <summary>
    /// One object with what the contract's template declares, key and value: a model moved from
    /// 5.x compares with its snapshot through exactly this.
    /// </summary>
    [TestMethod]
    public void It_is_the_object_the_contracts_template_declares()
    {
        CollectionAssert.AreEqual(Stored<IndexModels.ByHandWrittenSql>("Pg.Index"), Stored<SqlRawModels.IndexByHand>("Pg.Index"));
        Assert.AreEqual(0, Contexts.Diff<IndexModels.ByHandWrittenSql, SqlRawModels.IndexByHand>().Count);
        Assert.AreEqual(0, Contexts.Diff<SqlRawModels.IndexByHand, IndexModels.ByHandWrittenSql>().Count);

        CollectionAssert.AreEqual(Stored<Models.WithTheGranteeBesideSqlThatNamesNoColumn>("Pg.Exclusion"), Stored<SqlRawModels.ExclusionByHand>("Pg.Exclusion"));
        Assert.AreEqual(0, Contexts.Diff<Models.WithTheGranteeBesideSqlThatNamesNoColumn, SqlRawModels.ExclusionByHand>().Count);
        Assert.AreEqual(0, Contexts.Diff<SqlRawModels.ExclusionByHand, Models.WithTheGranteeBesideSqlThatNamesNoColumn>().Count);
    }

    /// <summary>
    /// A model against its own snapshot is no migration: the snapshot holds text, the model a
    /// lambda that was bound to it.
    /// </summary>
    [TestMethod]
    public void A_model_and_its_snapshot_differ_in_nothing()
    {
        using var context = Contexts.Of<SqlRawModels.Mixed>();
        var model = context.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        var snapshot = context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null)
            .GetRelationalModel();
        var differ = context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();

        Assert.AreEqual(0, differ.GetDifferences(snapshot, model).Count);
        Assert.AreEqual(0, differ.GetDifferences(model, snapshot).Count);
        Assert.IsTrue(differ.GetDifferences(null, snapshot).Count > 0, "The snapshot holds the index.");
    }

    /// <summary>A placeholder follows a rename of its column, and the index is rebuilt around it, as for all SQL written by hand (#209).</summary>
    [TestMethod]
    public void A_renamed_column_is_followed_by_the_placeholder_and_rebuilds_the_index()
        => CollectionAssert.AreEqual(
            new[]
            {
                "DROP INDEX ix_role_grant_mixed;",
                "RenameColumnOperation",
                """CREATE INDEX ix_role_grant_mixed ON role_grants ((upper(memo)) DESC, "RoleId") WHERE ("GranteeId" > 0 AND ("RoleId" % 2 = 0 OR memo ~ '^x'));""",
            },
            Contexts.Diff<SqlRawModels.Mixed, SqlRawModels.MixedWithTheNoteRenamed>().Shape());

    /// <summary>
    /// A placeholder in double quotes is the column, as every published version stored it: over a
    /// column PostgreSQL writes bare the SQL is right, and read as text the migration dropped a
    /// working index and created one over a column that is not there.
    /// </summary>
    [TestMethod]
    public void A_placeholder_in_double_quotes_is_the_column()
    {
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_quoted ON role_grants ("RoleId") WHERE "note" IS NOT NULL;""" },
            Contexts.Diff<Models.Bare, SqlRawModels.PathInQuotes>().Shape().Where(line => line.StartsWith("CREATE", StringComparison.Ordinal)).ToList());
        StringAssert.Contains(Stored<SqlRawModels.PathInQuotes>("Pg.Index").Single(), ""","where":[{"raw":"\""},{"col":"Note"},{"raw":"\" IS NOT NULL"}]""");
        CollectionAssert.AreEqual(Stored<SqlRawModels.PathInQuotesOf5x>("Pg.Index"), Stored<SqlRawModels.PathInQuotes>("Pg.Index"));
        Assert.AreEqual(0, Contexts.Diff<SqlRawModels.PathInQuotesOf5x, SqlRawModels.PathInQuotes>().Count);
    }

    /// <summary>
    /// Where a lambda becomes SQL, not at the first <c>migrations add</c>: the application's own
    /// model is refused too, which is the first thing a developer starts.
    /// </summary>
    [TestMethod]
    public void A_path_that_names_no_property_is_refused_when_the_model_is_finalized()
    {
        using var context = Contexts.Of<SqlRawModels.WithAPathThatNamesNothing>();

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);

        StringAssert.Contains(refused.Message, "Remark");
        StringAssert.Contains(refused.Message, "RoleGrant");
    }


    // ── The end of SQL written by hand (#546), and a comment in it (#547) ──

    // The statements of a new database's first migration, for the slot's declaration of each SQL, by the objects' names.
    private static List<string> Created(string slot, params string[] texts)
    {
        var declared = HostileSlots.All.Single(candidate => candidate.Name == slot);
        using var context = new HostileDb(
            new DbContextOptionsBuilder<HostileDb>()
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
                .ReplaceService<IModelCacheKeyFactory, HostileModelKey>()
                .UseNpgsql(Contexts.Offline, o => o.UseSchemaKit())
                .Options,
            modelBuilder =>
            {
                modelBuilder.HasPostgresExtension("btree_gist");
                modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
                modelBuilder.Entity<RoleGrant>().ToTable("grants").DeclarePostgresUnchecked(texts.Select((sql, at) => HostileSlots.Made(declared, sql, $"o{at}")));
            },
            []);
        return [.. context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Sql()
            .Where(sql => !sql.StartsWith("CREATE FUNCTION", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// SQL that ends with a line comment ends its line ahead of what the statement goes on with: a
    /// terminator, a parenthesis, the options of a key. Without the comment the statement is the
    /// text it was. What each leaves on a server is <c>HostileTextTests</c>' to say.
    /// </summary>
    [TestMethod]
    [DataRow("BTree key, where", "{RoleId} > 1", """CREATE INDEX o0 ON grants ("GranteeId") WITH (fillfactor = 70) WHERE "RoleId" > 1;""")]
    [DataRow("BTree key, where", "{RoleId} > 1 -- c", "CREATE INDEX o0 ON grants (\"GranteeId\") WITH (fillfactor = 70) WHERE \"RoleId\" > 1 -- c \n;")]
    [DataRow("BTree key, where", "{RoleId} > 1 -- c\n", "CREATE INDEX o0 ON grants (\"GranteeId\") WITH (fillfactor = 70) WHERE \"RoleId\" > 1 -- c \n;")]
    [DataRow("BTree key, where", "{RoleId} > 1;", """CREATE INDEX o0 ON grants ("GranteeId") WITH (fillfactor = 70) WHERE "RoleId" > 1;""")]
    [DataRow("BTree key, where", "{RoleId} > 1; -- of {Note}", "CREATE INDEX o0 ON grants (\"GranteeId\") WITH (fillfactor = 70) WHERE \"RoleId\" > 1 -- of \"Note\" \n;")]
    [DataRow("Key, collated, classed and ordered, the first of two", "lower({Note}) -- c", "CREATE INDEX o0 ON grants ((lower(\"Note\") -- c \n) COLLATE \"C\" text_pattern_ops DESC NULLS LAST, \"RoleId\") INCLUDE (\"GranteeId\") WITH (fillfactor = 70) WHERE \"RoleId\" > 1;")]
    [DataRow("Equal, first", "lower({Note}) -- c", "ALTER TABLE grants ADD CONSTRAINT o0 EXCLUDE USING gist ((lower(\"Note\") -- c \n) WITH =, \"Period\" WITH &&);")]
    [DataRow("Exclusion, where, ahead of the deferral", "{RoleId} > 1 -- c", "ALTER TABLE grants ADD CONSTRAINT o0 EXCLUDE USING gist (\"Period\" WITH &&) WHERE (\"RoleId\" > 1 -- c \n) DEFERRABLE INITIALLY DEFERRED;")]
    [DataRow("DeleteGuard, when", "{RoleId} > 1 -- c", "CREATE TRIGGER o0 BEFORE DELETE ON grants FOR EACH ROW WHEN (OLD.\"RoleId\" > 1 -- c \n) EXECUTE FUNCTION public.codometis_row_constraint();")]
    [DataRow("DeleteGuard, when", "{RoleId} > 1 -- of {Note}\n AND {Note} > 'a'", "CREATE TRIGGER o0 BEFORE DELETE ON grants FOR EACH ROW WHEN (OLD.\"RoleId\" > 1 -- of OLD.\"Note\"\n AND OLD.\"Note\" > 'a') EXECUTE FUNCTION public.codometis_row_constraint();")]
    [DataRow("DeleteGuard, when", "{RoleId} IS NULL OR {RevokedOn} IS NULL;", """CREATE TRIGGER o0 BEFORE DELETE ON grants FOR EACH ROW WHEN (OLD."RoleId" IS NULL OR OLD."RevokedOn" IS NULL) EXECUTE FUNCTION public.codometis_row_constraint();""")]
    [DataRow("DeleteGuard, when", "OLD.\"it's\" IS NOT NULL AND {Note} <> 'a; -- b'", "CREATE TRIGGER o0 BEFORE DELETE ON grants FOR EACH ROW WHEN (OLD.\"it's\" IS NOT NULL AND OLD.\"Note\" <> 'a; -- b' \n) EXECUTE FUNCTION public.codometis_row_constraint();")]
    [DataRow("DeleteGuard, when, a part of a lambda", "{RoleId} IN (1, 2) -- c", "CREATE TRIGGER o0 BEFORE DELETE ON grants FOR EACH ROW WHEN (((OLD.\"RoleId\" IN (1, 2) -- c \n) AND OLD.\"RoleId\" > 1)) EXECUTE FUNCTION public.codometis_row_constraint();")]
    [DataRow("a part of a lambda, first", "{RoleId} > 2 -- of {Note}", "CREATE INDEX o0 ON grants (\"GranteeId\") WHERE ((\"RoleId\" > 2 -- of \"Note\" \n) AND \"RoleId\" > 1);")]
    public void What_stands_behind_SQL_by_hand_is_in_no_comment_of_it(string slot, string sql, string statement)
        => Assert.AreEqual(statement, Created(slot, sql).Single());

    /// <summary>
    /// The create script of #530: the first statement has its end, so the second is a statement.
    /// </summary>
    [TestMethod]
    public void A_condition_that_ends_with_a_comment_does_not_take_in_the_next_statement()
        => CollectionAssert.AreEqual(
            new[]
            {
                "CREATE INDEX o0 ON grants (\"GranteeId\") WHERE \"GranteeId\" > 1 -- urgent \n;",
                "CREATE INDEX o1 ON grants (\"GranteeId\") WHERE \"GranteeId\" > 2;",
            },
            Created("BTree keys, where", "{GranteeId} > 1 -- urgent", "{GranteeId} > 2"));

    /// <summary>The two declarations of #547, with the comment that has no apostrophe as the control.</summary>
    [TestMethod]
    [DataRow("do not"), DataRow("don't")]
    public void An_apostrophe_in_a_comment_leaves_what_stands_behind_it(string word)
        => CollectionAssert.AreEqual(
            new[]
            {
                $"CREATE INDEX o0 ON grants (\"GranteeId\") WHERE \"RoleId\" > 1 -- {word} count drafts\n AND \"Note\" <> '{{Note}}';",
                $"CREATE INDEX o1 ON grants (\"GranteeId\") WHERE \"RoleId\" > 1 -- {word} count drafts\n AND \"RevokedOn\" IS NULL;",
            },
            Created(
                "BTree keys, where",
                $"{{RoleId}} > 1 -- {word} count drafts\n AND \"Note\" <> '{{Note}}'",
                $"{{RoleId}} > 1 -- {word} count drafts\n AND {{RevokedOn}} IS NULL"));
}
