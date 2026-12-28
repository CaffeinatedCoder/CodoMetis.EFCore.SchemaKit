using System.Linq.Expressions;
using System.Text;
using CodoMetis.EFCore.SchemaKit.Metadata.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

// This project has a namespace `Sql`, which is nearer than the kernel's class of that name.
using Sql = CodoMetis.EFCore.SchemaKit.Sql;

/// <summary>
/// <see cref="Sql.Raw{T}" /> in a lambda (issue 220): SQL written by hand comes out of the
/// translator as its own kind of segment, as written when it is the whole lambda and in
/// parentheses as a part of one, and nothing is derived from its text.
/// </summary>
[TestClass]
public sealed class SqlRawTests
{
    /// <summary>A template with its kinds of segment told apart: SQL written by hand between « and ».</summary>
    private static string Show(SqlTemplate template)
    {
        StringBuilder text = new();
        foreach (var segment in template.Segments)
        {
            _ = segment switch
            {
                SqlSegment.Raw raw       => text.Append('«').Append(raw.Sql).Append('»'),
                SqlSegment.Column column => text.Append('{').Append(column.Path).Append('}'),
                SqlSegment.Text written  => text.Append(written.Sql),
                _                        => throw new InvalidOperationException(),
            };
        }

        return text.ToString();
    }

    private static string E<T>(Expression<Func<Doc, T>> lambda)
        => Show(DeclarationBinder.Bind(UnboundLambda.Of(lambda, Shipped.Spelling, isPredicate: false), entityType: null));

    private static string P(Expression<Func<Doc, bool>> lambda)
        => Show(DeclarationBinder.Bind(UnboundLambda.Of(lambda, Shipped.Spelling, isPredicate: true), entityType: null));

    private static string Refused(Action declare) => Assert.ThrowsExactly<NotSupportedException>(declare).Message;

    /// <summary>
    /// Alone it is what the contract's own factory makes of the same text, which is what a 5.x
    /// reader makes of a filter and of an expression: the three have to be one object.
    /// </summary>
    [TestMethod]
    public void As_the_whole_lambda_it_is_the_SQL_as_written()
    {
        Assert.AreEqual("«lower(»{Code}«)»", E(x => Sql.Raw<string>("lower({Code})")));
        Assert.AreEqual("{CreatedAt}« IS NULL»", P(x => Sql.Raw<bool>("{CreatedAt} IS NULL")));
        Assert.AreEqual("«a > 0 OR b»", P(x => Sql.Raw<bool>("a > 0 OR b")));

        Assert.AreEqual(
            SqlTemplate.Raw("lower({Code}) || {Address.City}"),
            DeclarationBinder.Bind(UnboundLambda.Of((Expression<Func<Doc, string>>)(x => Sql.Raw<string>("lower({Code}) || {Address.City}")), Shipped.Spelling, isPredicate: false), entityType: null));
        Assert.AreEqual("«lower(»{Code}«)»", E<object>(x => Sql.Raw<string>("lower({Code})")), "Under the conversion a key of object adds.");
    }

    /// <summary>
    /// A placeholder and nothing else is the column, as the property is: one index however it was
    /// said, and no key in parentheses of its own for it.
    /// </summary>
    [TestMethod]
    public void A_placeholder_alone_is_the_column()
    {
        Assert.AreEqual(new KeyTarget.Column("Code"), KeyTarget.Of((Expression<Func<Doc, string>>)(x => Sql.Raw<string>("{Code}")), Shipped.Spelling));
        Assert.IsInstanceOfType<KeyTarget.Template>(KeyTarget.Of((Expression<Func<Doc, string>>)(x => Sql.Raw<string>("{Code} ")), Shipped.Spelling));
    }

    /// <summary>Nothing knows what the SQL binds as, so it never stands bare beside an operator.</summary>
    [TestMethod]
    public void As_a_part_it_stands_in_parentheses()
    {
        Assert.AreEqual("({Rank} > 0 AND («a > 0 OR b»))", P(x => x.Rank > 0 && Sql.Raw<bool>("a > 0 OR b")));
        Assert.AreEqual("(«a + 1») > {Rank}", P(x => Sql.Raw<int>("a + 1") > x.Rank));
        Assert.AreEqual("lower((«a || b»))", E(x => Sql.Raw<string>("a || b").ToLower()));
        Assert.AreEqual("({Code} || coalesce((«a»), ''))", E(x => x.Code + Sql.Raw<string>("a")));
        Assert.AreEqual("coalesce({Name}, («a»))", E(x => x.Name ?? Sql.Raw<string>("a")));
    }

    /// <summary>
    /// A char is compared with a number in no declaration (#619), and SQL written by hand says itself what
    /// is compared: a character's code beside a number, a character beside a char.
    /// </summary>
    [TestMethod]
    public void Beside_a_char_or_a_number_it_is_not_judged()
    {
        Assert.AreEqual("(«ascii(»{Grade}«)») = {Rank}", P(x => Sql.Raw<int>("ascii({Grade})") == x.Rank));
        Assert.AreEqual("{Grade} = («chr(»{Rank}«)»)", P(x => x.Grade == Sql.Raw<int>("chr({Rank})")));
        Assert.AreEqual("{Rank} <> («ascii(»{Grade}«)»)", P(x => x.Rank != Sql.Raw<char>("ascii({Grade})")));

        // Nor under a cast that is left out, alone, joined, in a ??, and beside a value: a character
        // where C# compares the two as ints, and otherwise the number it is. As preview.7 wrote each.
        long wide = 65;
        Assert.AreEqual("(«ascii(»{Grade}«)») = 65", P(x => (int)Sql.Raw<char>("ascii({Grade})") == wide));
        Assert.AreEqual("({Grade}) = 'A'", P(x => Sql.Raw<char>("{Grade}") == 65));
        Assert.AreEqual("({Grade}) = {Grade}", P(x => (char)Sql.Raw<char>("{Grade}") == x.Grade));
        Assert.AreEqual("({Grade}) = 'A'", P(x => (char)Sql.Raw<char>("{Grade}") == 'A'));
        Assert.AreEqual("({Grade}) = 65", P(x => (object)Sql.Raw<char>("{Grade}") == (object)65m));
        Assert.AreEqual("({Grade}) = 70000", P(x => Sql.Unchecked((IComparable)Sql.Raw<char>("{Grade}")) == (IComparable)70000L));
        Assert.AreEqual("({Code} || («ascii(»{Grade}«)»)) = 'a65'", P(x => x.Code + (int)(char)Sql.Raw<char>("ascii({Grade})") == "a65"));
        Assert.AreEqual("coalesce((«ascii(»{Grade}«)»), 0)", E(x => Sql.Raw<char?>("ascii({Grade})") ?? 0));
        StringAssert.Contains(Refused(() => P(x => x.Grade == x.Rank)), "compares a char with a number");
    }

    /// <summary>A condition written by hand is negated as a whole, also when the negation is pushed through.</summary>
    [TestMethod]
    public void A_negation_is_written_around_it()
    {
        Assert.AreEqual("NOT («a > 0»)", P(x => !Sql.Raw<bool>("a > 0")));
        Assert.AreEqual("({Name} = 'x' OR NOT («a > 0»))", P(x => !(x.Name != "x" && Sql.Raw<bool>("a > 0"))));
    }

    /// <summary>
    /// What <c>T</c> says of null is all there is: a value type cannot be null, its
    /// <c>Nullable&lt;T&gt;</c> can, and a reference type is taken to be, since a tree does not
    /// tell <c>string</c> from <c>string?</c>.
    /// </summary>
    [TestMethod]
    public void Its_type_says_whether_it_can_be_null()
    {
        Assert.AreEqual("(«a») <> 1", P(x => Sql.Raw<int>("a") != 1));
        Assert.AreEqual("((«a») <> 1 OR («a») IS NULL)", P(x => Sql.Raw<int?>("a") != 1));
        Assert.AreEqual("((«a») <> 'x' OR («a») IS NULL)", P(x => Sql.Raw<string>("a") != "x"));
        Assert.AreEqual("(«a») IS NULL", P(x => Sql.Raw<string>("a") == null));
        Assert.AreEqual("(«a») IS NOT NULL", P(x => Sql.Raw<int?>("a").HasValue));
        Assert.AreEqual("((«a») = {Name} OR ((«a») IS NULL AND {Name} IS NULL))", P(x => Sql.Raw<string>("a") == x.Name));
    }

    /// <summary>
    /// A placeholder is a property path outside a literal, by the grammar of every template. A
    /// quote in the SQL does not move where the next mark is looked for.
    /// </summary>
    [TestMethod]
    public void A_placeholder_is_a_column_and_a_literal_is_left_alone()
    {
        Assert.AreEqual("{Code}« = 'it''s {Name}' AND »{Address.Zip}« IS NULL»", P(x => Sql.Raw<bool>("{Code} = 'it''s {Name}' AND {Address.Zip} IS NULL")));
        Assert.AreEqual("(((«'») AND («'»)) AND {Rank} = 1)", P(x => Sql.Raw<bool>("'") && Sql.Raw<bool>("'") && x.Rank == 1), "An unbalanced quote stays in its own SQL.");
        Assert.AreEqual("{Code} = '﷐a﷑'", P(x => x.Code == "﷐a﷑"), "A value that holds the marks is a literal.");
    }

    /// <summary>
    /// The marker reads no parameter, so the visitor that reads the captured values took it for
    /// one and called it. What it is handed is a value, and is read where the lambda is written.
    /// </summary>
    [TestMethod]
    public void The_SQL_is_read_where_the_lambda_is_written_and_the_marker_is_never_called()
    {
        var sql = "a > 0";
        Expression<Func<Doc, bool>> lambda = x => Sql.Raw<bool>(sql);
        var unbound = UnboundLambda.Of(lambda, Shipped.Spelling, isPredicate: true);
        sql = "a < 0";

        Assert.AreEqual("«a > 0»", Show(DeclarationBinder.Bind(unbound, entityType: null)));
        Assert.AreEqual(unbound, UnboundLambda.Of((Expression<Func<Doc, bool>>)(x => Sql.Raw<bool>("a > 0")), Shipped.Spelling, isPredicate: true), "Said twice, the two are one.");

        // Without the visitor too, as the translator's own tests call it.
        var limit = 3;
        StringAssert.Contains(LambdaTranslator.Predicate((Expression<Func<Doc, bool>>)(x => Sql.Raw<int>("a") > limit), Shipped.Spelling), "> 3");
    }

    [TestMethod]
    public void Called_it_throws()
        => StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => Sql.Raw<bool>("a > 0")).Message, "cannot be called");

    [TestMethod]
    public void What_is_no_SQL_is_refused_where_the_lambda_is_written()
    {
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>(x.Code))), "is read from the entity");
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>(" "))), "holds no SQL");
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>(null!))), "holds no SQL");
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>("a = '﷐'"))), "U+FDD0");
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>(Sql.Raw<string>("a")))), "is read from the entity");
    }

    /// <summary>
    /// A quote that does not end a literal, and a literal without a quote: the scan for
    /// placeholders reads neither, and replaced a property's name inside one (issue 224). Without
    /// braces there is nothing to replace, and the text is taken.
    /// </summary>
    [TestMethod]
    public void A_literal_the_scan_cannot_read_is_refused_beside_braces()
    {
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>(@"length(E'it\'s {Code}') = 11"))), "a literal that is not read");
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>("$q${Code}$q$ = {Name}"))), "a literal that is not read");
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>("$${Code}$$ = 'a'"))), "a literal that is not read");

        Assert.AreEqual(@"«length(E'it\'s') = 4»", P(x => Sql.Raw<bool>(@"length(E'it\'s') = 4")));
        Assert.AreEqual("«$q$a$q$ = 'a'»", P(x => Sql.Raw<bool>("$q$a$q$ = 'a'")));
        Assert.AreEqual("{Rank}« > $1»", P(x => Sql.Raw<bool>("{Rank} > $1")), "One dollar sign is no quote.");
    }

    /// <summary>
    /// The scan passes over a comment: a quote in one opens no literal beyond it (issue 547).
    /// Within the comment nothing is read otherwise than before, by its own quotes, so a text that
    /// was read right is stored as it was.
    /// </summary>
    [TestMethod]
    [DataRow("{Rank} > 1 -- do not\n AND {Name} <> '{Code}'", "{Rank}« > 1 -- do not\n AND »{Name}« <> '{Code}'»", DisplayName = "The control")]
    [DataRow("{Rank} > 1 -- don't\n AND {Name} <> '{Code}'", "{Rank}« > 1 -- don't\n AND »{Name}« <> '{Code}'»", DisplayName = "A line comment")]
    [DataRow("{Rank} > 1 -- don't\r AND {Name} <> '{Code}'", "{Rank}« > 1 -- don't\r AND »{Name}« <> '{Code}'»", DisplayName = "A line that ends with a carriage return")]
    [DataRow("{Rank} > 1 /* don't */ AND {Name} <> '{Code}'", "{Rank}« > 1 /* don't */ AND »{Name}« <> '{Code}'»", DisplayName = "A block comment")]
    [DataRow("/* a /* b */ don't */ {Name} <> '{Code}'", "«/* a /* b */ don't */ »{Name}« <> '{Code}'»", DisplayName = "One inside another, as PostgreSQL and SQL Server read it")]
    [DataRow("/* a /* don't */ {Name} <> '{Code}'", "«/* a /* don't */ »{Name}« <> '{Code}'»", DisplayName = "One that does not nest, as SQLite reads it")]
    [DataRow("{Name} <> '-- {Code}' AND {Rank} > 1", "{Name}« <> '-- {Code}' AND »{Rank}« > 1»", DisplayName = "Two dashes in a literal")]
    [DataRow("{Name} <> '/* {Code}' AND {Rank} > 1", "{Name}« <> '/* {Code}' AND »{Rank}« > 1»", DisplayName = "A block's start in a literal")]
    [DataRow("\"a--b\" <> 'x\n{Code}' AND {Rank} > 1", "«\"a--b\" <> 'x\n{Code}' AND »{Rank}« > 1»", DisplayName = "Two dashes in a name")]
    [DataRow("[a/*b] <> 'x\n{Code}' AND {Rank} > 1", "«[a/*b] <> 'x\n{Code}' AND »{Rank}« > 1»", DisplayName = "A block's start in a name in brackets")]
    [DataRow("{Rank} > 1 -- of {Name}", "{Rank}« > 1 -- of »{Name}", DisplayName = "A path in a comment is one, as before")]
    [DataRow("{Rank} > 1 -- not '{Name}'\n AND {Name} > 'a'", "{Rank}« > 1 -- not '{Name}'\n AND »{Name}« > 'a'»", DisplayName = "Quoted in a comment it is none, as before")]
    [DataRow("{Rank} > 1 -- c:\\'\n AND {Name} > 'a'", "{Rank}« > 1 -- c:\\'\n AND »{Name}« > 'a'»", DisplayName = "A backslash before a quote in a comment")]
    [DataRow("{Rank} > 1 -- costs $$ {Name}", "{Rank}« > 1 -- costs $$ »{Name}", DisplayName = "Two dollar signs in a comment")]
    public void A_quote_in_a_comment_opens_no_literal(string sql, string stored) => Assert.AreEqual(stored, P(x => Sql.Raw<bool>(sql)));

    /// <summary>A literal the scan cannot read is refused beside a comment too, whichever comes first.</summary>
    [TestMethod]
    [DataRow("{Rank} > 1 -- c\n AND {Name} <> E'it\\'s'")]
    [DataRow("{Name} <> E'it\\'s -- {Code}'")]
    [DataRow("{Name} <> $$-- {Code}$$")]
    [DataRow("/* c */ {Name} <> $q$ -- {Code}$q$")]
    [DataRow("[it's] > 1 AND a = $$b$$ OR [it's] < {Rank}", DisplayName = "In the second reading alone, where brackets are names")]
    [DataRow("/* /* */ it's */ a = $$b$$ AND {Rank} > 1 -- it's", DisplayName = "In the reading in which a comment holds no other")]
    public void A_literal_the_scan_cannot_read_is_refused_beside_a_comment(string sql)
        => StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>(sql))), "a literal that is not read");

    /// <summary>
    /// An apostrophe in a delimited name opens no literal (issue 558): between double quotes on every
    /// database, in brackets and backticks where the text ends that way and does not end as a
    /// subscript, which is what PostgreSQL's brackets are.
    /// </summary>
    [TestMethod]
    [DataRow("\"its\" <> '{Code}'", "«\"its\" <> '{Code}'»", DisplayName = "The control")]
    [DataRow("\"it's\" <> '{Code}'", "«\"it's\" <> '{Code}'»", DisplayName = "Double quotes, a literal behind it")]
    [DataRow("\"it's\" > 1 AND {Rank} > 1", "«\"it's\" > 1 AND »{Rank}« > 1»", DisplayName = "Double quotes, a path behind it")]
    [DataRow("\"it's \"\"a\" <> '{Code}'", "«\"it's \"\"a\" <> '{Code}'»", DisplayName = "A doubled quote in the name")]
    [DataRow("{Name} = 'a \" b' AND {Rank} > 1", "{Name}« = 'a \" b' AND »{Rank}« > 1»", DisplayName = "A double quote in a literal")]
    [DataRow("[it's] <> '{Code}'", "«[it's] <> '{Code}'»", DisplayName = "Brackets, a literal behind it")]
    [DataRow("[it's] > 1 AND {Rank} > 1", "«[it's] > 1 AND »{Rank}« > 1»", DisplayName = "Brackets, a path behind it")]
    [DataRow("[a]]it's] <> '{Code}'", "«[a]]it's] <> '{Code}'»", DisplayName = "A doubled bracket in the name")]
    [DataRow("`it's` <> '{Code}'", "«`it's` <> '{Code}'»", DisplayName = "Backticks, as SQLite takes them")]
    [DataRow("[a--b] <> '{Code}' AND [it's] > 1", "«[a--b] <> '{Code}' AND [it's] > 1»", DisplayName = "Two hyphens in a name, and readings that agree")]
    [DataRow("[it's] = [it's] AND {Rank} > 1", "«[it's] = [it's] AND »{Rank}« > 1»", DisplayName = "Two readings that agree")]
    [DataRow("{Name} = ANY (ARRAY['a', '{Code}']) AND {Rank} > 1", "{Name}« = ANY (ARRAY['a', '{Code}']) AND »{Rank}« > 1»", DisplayName = "A subscript, as PostgreSQL has it")]
    [DataRow("{Name} = ANY (ARRAY['a]', '{Code}']) AND {Rank} > 1", "{Name}« = ANY (ARRAY['a]', '{Code}']) AND »{Rank}« > 1»", DisplayName = "One with a bracket in a literal")]
    [DataRow("(ARRAY['a'])[1] = {Name}", "«(ARRAY['a'])[1] = »{Name}", DisplayName = "One of a number")]
    [DataRow("{Name} <> '5$–6$' AND {Rank} > 1", "{Name}« <> '5$–6$' AND »{Rank}« > 1»", DisplayName = "Two dollar signs in a literal, with no ASCII between them")]
    [DataRow("{Name} <> '5$–6$' AND {Rank} > 1 -- c", "{Name}« <> '5$–6$' AND »{Rank}« > 1 -- c»", DisplayName = "The same ahead of a comment")]
    [DataRow("{Name} <> '$a$' AND {Rank} > 1", "{Name}« <> '$a$' AND »{Rank}« > 1»", DisplayName = "What a tag looks like, in a literal")]
    [DataRow("\"a{Rank}\" > 1 AND \"{Rank}b\" > {Rank}", "«\"a{Rank}\" > 1 AND \"{Rank}b\" > »{Rank}", DisplayName = "Braces in a name in double quotes")]
    [DataRow("\"{Name}\" IS NOT NULL", "«\"»{Name}«\" IS NOT NULL»", DisplayName = "A path alone in double quotes is the column, as before")]
    [DataRow("[{Name}] IS NOT NULL AND [it's] > 1", "«[»{Name}«] IS NOT NULL AND [it's] > 1»", DisplayName = "And in brackets that are a name")]
    [DataRow("(a[b[1]] = {Rank}OR c[2] > 1)", "«(a[b[1]] = »{Rank}«OR c[2] > 1)»", DisplayName = "Two brackets that end two subscripts")]
    [DataRow("d [e [1]] = {Rank}OR c[2] > 1", "«d [e [1]] = »{Rank}«OR c[2] > 1»", DisplayName = "The same behind a blank")]
    [DataRow("d [e[1]]={Rank}AND(c[2]>1)", "«d [e[1]]=»{Rank}«AND(c[2]>1)»", DisplayName = "And with no other blank")]
    [DataRow("(ARRAY [[NOT{Name}],[true]])[1][1]", "«(ARRAY [[NOT»{Name}«],[true]])[1][1]»", DisplayName = "A path beside a word behind a bracket")]
    [DataRow("(d)[abs{Rank}] > 1 AND e[1][abs{Rank}] > 1", "«(d)[abs»{Rank}«] > 1 AND e[1][abs»{Rank}«] > 1»", DisplayName = "In a subscript behind a parenthesis and behind another")]
    [DataRow("x = ANY (ARRAY [{Name},'b{Rank}c'])", "«x = ANY (ARRAY [»{Name}«,'b{Rank}c'])»", DisplayName = "Beside a letter in a literal of an array alone")]
    [DataRow("true = ANY (ARRAY[NOT{Name}])", "«true = ANY (ARRAY[NOT»{Name}«])»", DisplayName = "A path beside a word in an array")]
    [DataRow("true = ANY (ARRAY [{Name}IS NULL])", "«true = ANY (ARRAY [»{Name}«IS NULL])»", DisplayName = "The same behind a blank, ahead of the word")]
    [DataRow("true = ANY (ARRAY [NOT{Name}])", "«true = ANY (ARRAY [NOT»{Name}«])»", DisplayName = "A path beside a word in an array behind a blank")]
    [DataRow("true = ANY (ARRAY /* c */ -- OR\n [NOT{Name}])", "«true = ANY (ARRAY /* c */ -- OR\n [NOT»{Name}«])»", DisplayName = "Behind comments")]
    [DataRow("(ARRAY[[NOT{Name}],[NOT{Rank}],[true]])[1][1]", "«(ARRAY[[NOT»{Name}«],[NOT»{Rank}«],[true]])[1][1]»", DisplayName = "In each part of an array of arrays")]
    [DataRow("[n]]m] > 1 AND true = ANY (ARRAY[[NOT{Name}],[NOT{Rank}],[true]])", "«[n]]m] > 1 AND true = ANY (ARRAY[[NOT»{Name}«],[NOT»{Rank}«],[true]])»", DisplayName = "The same behind brackets that do not balance")]
    [DataRow("(\"d\")[1] > 1 AND \"d\" [abs{Rank}] > {Tags}[abs{Rank}]", "«(\"d\")[1] > 1 AND \"d\" [abs»{Rank}«] > »{Tags}«[abs»{Rank}«]»", DisplayName = "In a subscript behind a name in quotes and behind a path")]
    [DataRow("t.or [abs{Rank}] > t /* c */. or[abs{Rank}] + floor [abs{Rank}]", "«t.or [abs»{Rank}«] > t /* c */. or[abs»{Rank}«] + floor [abs»{Rank}«]»", DisplayName = "Behind a column named like an operator, and behind a word that ends like one")]
    [DataRow("NOT [a{Rank}b] = 1 AND [a{Rank}b] = 2 or\n[a{Rank}b] LIKE [a{Rank}b]", "«NOT [a{Rank}b] = 1 AND [a{Rank}b] = 2 or\n[a{Rank}b] LIKE [a{Rank}b]»", DisplayName = "In names behind the words no subscript stands behind")]
    [DataRow("CASE [a{Rank}b] WHEN [a{Rank}b] THEN [a{Rank}b] ELSE [a{Rank}b] END", "«CASE [a{Rank}b] WHEN [a{Rank}b] THEN [a{Rank}b] ELSE [a{Rank}b] END»", DisplayName = "And behind those of a CASE")]
    [DataRow("COALESCE([dbo].[a{Rank}b],[a{Rank}b])>[a{Rank}b]", "«COALESCE([dbo].[a{Rank}b],[a{Rank}b])>[a{Rank}b]»", DisplayName = "In names behind a dot, a parenthesis, a comma and an operator")]
    [DataRow("1 = [a{Rank}b c]", "«1 = [a»{Rank}«b c]»", DisplayName = "A path as before in brackets with a blank")]
    [DataRow("1 = [a{Rank}b''c]", "«1 = [a»{Rank}«b''c]»", DisplayName = "With a literal")]
    [DataRow("1 = [a[b{Rank}c]", "«1 = [a[b»{Rank}«c]»", DisplayName = "With another bracket")]
    [DataRow("1 = [a{Rank}b]]c]", "«1 = [a»{Rank}«b]]c]»", DisplayName = "With a doubled one")]
    [DataRow("[a\"b] <> '{Code}' OR [a\"b] IS NULL", "«[a\"b] <> '{Code}' OR [a\"b] IS NULL»", DisplayName = "A double quote in two names, a literal or a name between them")]
    [DataRow("[a{Rank}b] > {Rank}", "«[a{Rank}b] > »{Rank}", DisplayName = "Braces beside a letter in brackets")]
    [DataRow("[{Rank}b] > {Rank}", "«[{Rank}b] > »{Rank}", DisplayName = "Ahead of a letter alone")]
    [DataRow("`a{Rank}b` > {Rank}", "«`a{Rank}b` > »{Rank}", DisplayName = "In backticks")]
    [DataRow("d['a{Rank}'] > {Rank}", "«d['a{Rank}'] > »{Rank}", DisplayName = "In a literal in brackets")]
    [DataRow("x [{Rank}, 'b{Rank}c'] > 1", "«x [»{Rank}«, 'b{Rank}c'] > 1»", DisplayName = "Beside a letter in a literal, in the brackets of a path")]
    [DataRow("{Rank} = ANY (ARRAY[{Rank}, 1])", "{Rank}« = ANY (ARRAY[»{Rank}«, 1])»", DisplayName = "A path in a subscript's brackets")]
    public void An_apostrophe_in_a_delimited_name_opens_no_literal(string sql, string stored) => Assert.AreEqual(stored, P(x => Sql.Raw<bool>(sql)));

    /// <summary>Where brackets can be names or a literal's two ends, and a brace is in a literal by one of the two alone, the text is refused.</summary>
    [TestMethod]
    [DataRow("[it's] <> '{Code}' OR [it's] IS NULL")]
    [DataRow("`it's` <> '{Code}' OR `it's` IS NULL")]
    [DataRow("d['a]'] = '{Code}' OR a > 'it' -- it's", DisplayName = "A subscript with a bracket in its text")]
    [DataRow("/* /* */ it's */ a > '{Code}' -- it's", DisplayName = "A comment in another")]
    public void Brackets_that_can_be_read_in_two_ways_are_refused_beside_braces(string sql)
    {
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<bool>(sql))), "brackets or backticks with a quote or a comment sign in them");
        Assert.AreEqual("«" + sql.Replace("{Code}", "a") + "»", P(x => Sql.Raw<bool>(sql.Replace("{Code}", "a"))), "Without braces there is nothing to tell apart.");
    }

    /// <summary>
    /// What a 5.x reader makes of a filter is read as 5.x read it, an apostrophe in a comment
    /// among the quotes: its index was built from that.
    /// </summary>
    [TestMethod]
    public void The_scan_of_a_5x_filter_is_the_one_it_was()
    {
        Assert.AreEqual("{Rank}« > 1 -- don't\n AND {Name} IS NULL»", Show(SqlTemplate.Raw("{Rank} > 1 -- don't\n AND {Name} IS NULL")));
        Assert.AreEqual("{Rank}« > 1 -- don't\n AND n <> '»{Name}«'»", Show(SqlTemplate.Raw("{Rank} > 1 -- don't\n AND n <> '{Name}'")));

        // A path in quotes of the filter's own is one to both, so the index of such a filter is no migration.
        const string delimited = "\"{Name}\" IS NOT NULL";
        Assert.AreEqual(P(x => Sql.Raw<bool>(delimited)), Show(SqlTemplate.Raw(delimited)));
    }

    /// <summary>What stands around it is still checked: a conversion that can change the value has no spelling here either.</summary>
    [TestMethod]
    public void A_conversion_of_it_is_held_to_the_same_table()
    {
        Assert.AreEqual("(«a») = 5", P(x => Sql.Raw<short>("a") == 5));
        StringAssert.Contains(Refused(() => P(x => (int)Sql.Raw<decimal>("a") == 2)), "converts Decimal to Int32");
        StringAssert.Contains(Refused(() => P(x => Sql.Raw<DocStatus>("a") == DocStatus.Final)), "compares an enum");
    }
}
