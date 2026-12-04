using System.Globalization;
using System.Text;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CodoMetis.EFCore.SchemaKit.Tests.Sql;

/// <summary>
/// Whether two names are one, as the kernel's own dialect says it for a provider nobody measured
/// (#396; decided with #200 on 2026-12-04): equal is one name, different under the strictest
/// reading is two, and the rest is not decided without the database. The strictest reading is a
/// table of the kernel's own and no culture's comparison.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class NameComparisonTests
{
    private sealed class Plain(DbContextOptions<Plain> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    private static NameComparison Compared(Provider provider, string first, string second)
    {
        using var context = new Plain(new DbContextOptionsBuilder<Plain>().Use(provider).UseSchemaKit().Options);
        var dialect = context.GetService<ISchemaDialect>();
        return dialect.Compare(dialect.Identifier(first), dialect.Identifier(second));
    }

    /// <summary>
    /// The seven pairs SQL Server was asked about under five collations
    /// (<c>SqlServerNameComparisonLiveTests</c>), as the dialect of a provider without a package
    /// answers them. A trailing blank is not decided here: SQL Server passes it over under every
    /// collation, and PostgreSQL and SQLite under none.
    /// </summary>
    [TestMethod]
    [DataRow("IX_a", "IX_a", NameComparison.OneName)]
    [DataRow("IX_orders", "IX_ORDERS", NameComparison.NotDecided)]
    [DataRow("IX_Straße", "IX_Strasse", NameComparison.NotDecided)]
    [DataRow("IX_cafe", "IX_café", NameComparison.NotDecided)]
    [DataRow("IX_i", "IX_I", NameComparison.NotDecided)]
    [DataRow("IX_a", "IX_ａ", NameComparison.NotDecided)]
    [DataRow("IX_a", "IX_a ", NameComparison.NotDecided)]
    [DataRow("IX_a", "IX_b", NameComparison.TwoNames)]
    public void The_pairs_the_server_was_asked_about(string first, string second, NameComparison expected)
    {
        foreach (var provider in Enum.GetValues<Provider>())
        {
            Assert.AreEqual(expected, Compared(provider, first, second), $"{provider}: '{first}' and '{second}'");
            Assert.AreEqual(expected, Compared(provider, second, first), $"{provider}: '{second}' and '{first}'");
        }
    }

    /// <summary>
    /// What else the strictest reading passes over, a row for each rule of the table: an accent
    /// written as a mark of its own, a letter Unicode does not decompose, a ligature, the case
    /// of Greek and Cyrillic and Armenian letters, a final sigma, the kana type, a half-width
    /// kana, a small kana, a symbol that is a letter. And trailing blanks, behind a name of
    /// ASCII and behind one that is not: the first is compared without the table, the second
    /// through it, so each has its rows.
    /// </summary>
    [TestMethod]
    [DataRow("IX_café", "IX_café")]
    [DataRow("IX_café", "IX_CAFE")]
    [DataRow("IX_ß", "IX_SS")]
    [DataRow("IX_ẞ", "IX_ss")]
    [DataRow("IX_Æ", "IX_ae")]
    [DataRow("IX_œ", "IX_OE")]
    [DataRow("IX_ø", "IX_o")]
    [DataRow("IX_Đ", "IX_d")]
    [DataRow("IX_ł", "IX_L")]
    [DataRow("IX_ı", "IX_I")]
    [DataRow("IX_İ", "IX_i")]
    [DataRow("IX_ﬁ", "IX_FI")]
    [DataRow("IX_Заказы", "IX_ЗАКАЗЫ")]
    [DataRow("IX_ё", "IX_Е")]
    [DataRow("IX_ΑΒΓ", "IX_αβγ")]
    [DataRow("IX_ός", "IX_ΟΣ")]
    [DataRow("IX_Աբ", "IX_աԲ")]
    [DataRow("IX_かな", "IX_カナ")]
    [DataRow("IX_ｶﾅ", "IX_カナ")]
    [DataRow("IX_が", "IX_カ")]
    [DataRow("IX_ァ", "IX_あ")]
    [DataRow("IX_Ｏｒｄｅｒｓ", "IX_orders")]
    [DataRow("IX_\u212A", "IX_k")]
    [DataRow("IX_a  ", "IX_A")]
    [DataRow("IX_É ", "IX_é")]
    [DataRow("IX_é ", "IX_é")]
    [DataRow("IX_Заказы  ", "IX_заказы")]
    public void What_a_collation_may_pass_over_is_not_decided(string first, string second)
    {
        Assert.AreEqual(NameComparison.NotDecided, Compared(Provider.SqlServer, first, second));
        Assert.AreEqual(NameComparison.NotDecided, Compared(Provider.SqlServer, second, first));
    }

    /// <summary>
    /// Two names that differ in a letter, in a digit, in their length or in a character that is
    /// no letter are two under every reading, also where they hold letters the table folds, and
    /// letters it does not have.
    /// </summary>
    [TestMethod]
    [DataRow("IX_orders_a", "IX_orders_b")]
    [DataRow("IX_orders", "IX_orders_2")]
    [DataRow("IX_orders", "IX-orders")]
    [DataRow("IX_a", "IX_a\t")]
    [DataRow(" IX_a", "IX_a")]
    [DataRow("IX_Aufträge_Datum", "IX_Aufträge_Kunde")]
    [DataRow("IX_Заказы_Дата", "IX_Заказы_Клиент")]
    [DataRow("IX_订单_日期", "IX_订单_客户")]
    [DataRow("IX_カナ", "IX_カネ")]
    [DataRow("IX_é", "IX_f")]
    [DataRow("IX_ss", "IX_s")]
    public void Two_names_that_differ_in_more_are_two(string first, string second)
    {
        Assert.AreEqual(NameComparison.TwoNames, Compared(Provider.SqlServer, first, second));
        Assert.AreEqual(NameComparison.TwoNames, Compared(Provider.SqlServer, second, first));
    }

    /// <summary>
    /// A record of where the table ends: a character it does not have is compared as it is. A
    /// mathematical bold A is the letter to Unicode, and outside the Basic Multilingual Plane,
    /// which the table does not cover; a Georgian letter has a case the table does not have.
    /// Two such names are two here, and a database whose collation takes them for one refuses
    /// the migration when it is applied. When the table gains a range, its row moves to
    /// <see cref="What_a_collation_may_pass_over_is_not_decided" />.
    /// </summary>
    [TestMethod]
    [DataRow("IX_\U0001D400", "IX_a")]
    [DataRow("IX_Ⴀ", "IX_ⴀ")]
    public void A_character_the_table_does_not_have_is_compared_as_it_is(string first, string second)
        => Assert.AreEqual(NameComparison.TwoNames, Compared(Provider.SqlServer, first, second));

    /// <summary>
    /// The comparison is the code's own and asks no culture. Under invariant globalization, where
    /// <c>dotnet ef migrations add</c> runs like anywhere else, .NET's culture comparison passes
    /// over case alone, and an accent is another name to it; and a Turkish culture takes
    /// <c>i</c> and <c>I</c> for two letters. Neither moves an answer here: the rows above are
    /// asked again with the thread in a Turkish culture.
    /// </summary>
    [TestMethod]
    public void The_answer_does_not_move_with_the_culture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");

            Assert.AreEqual(NameComparison.NotDecided, Compared(Provider.SqlServer, "IX_i", "IX_I"));
            Assert.AreEqual(NameComparison.NotDecided, Compared(Provider.SqlServer, "IX_TITLE", "IX_title"));
            Assert.AreEqual(NameComparison.TwoNames, Compared(Provider.SqlServer, "IX_a", "IX_b"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    /// <summary>
    /// The letters of ASCII are folded without the table, and that way and the table's agree:
    /// for every two characters of ASCII, alone and behind a letter the table folds, which
    /// takes the other way.
    /// </summary>
    [TestMethod]
    public void The_way_for_ASCII_and_the_way_through_the_table_agree()
    {
        List<string> disagreed = [];
        for (var a = (char)0x21; a < 0x7F; a++)
        {
            for (var b = (char)0x21; b < 0x7F; b++)
            {
                var plain = NameFold.Differ($"x{a}", $"x{b}");
                var throughTheTable = NameFold.Differ($"é{a}", $"é{b}");
                if (plain != throughTheTable || plain != (char.ToLowerInvariant(a) != char.ToLowerInvariant(b))) disagreed.Add($"{a}{b}");
            }
        }

        Assert.AreEqual(0, disagreed.Count, string.Join(" ", disagreed));
    }

    // ── The table ──

    private static readonly (int From, int To)[] Ranges =
        [(0x80, 0x58F), (0x1E00, 0x1FFF), (0x2100, 0x214F), (0x3041, 0x30FF), (0xFB00, 0xFB06), (0xFF01, 0xFFEF)];

    /// <summary>The letters Unicode does not decompose, and what each is written as: the lines of the table written by hand.</summary>
    private static readonly (string Letters, string[] Written)[] ByHand =
    [
        ("ß", ["ss"]),
        ("æœ", ["ae", "oe"]),
        ("øðđħłı", ["o", "d", "d", "h", "l", "i"]),
        ("ς", ["σ"]),
        ("ґ", ["г"]),
        ("ァィゥェォッャュョヮヵヶ", ["ア", "イ", "ウ", "エ", "オ", "ツ", "ヤ", "ユ", "ヨ", "ワ", "カ", "ケ"]),
    ];

    /// <summary>The table as the runtime's Unicode data writes it: the rule its header states.</summary>
    private static string Written()
    {
        Dictionary<char, string> byHand = [];
        foreach (var (letters, written) in ByHand)
            for (var i = 0; i < letters.Length; i++) byHand[letters[i]] = written[i];

        string Once(char character)
        {
            StringBuilder folded = new();
            foreach (var part in character.ToString().Normalize(NormalizationForm.FormKD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(part) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;

                var lower = char.ToLowerInvariant(part);
                if (lower is >= 'ぁ' and <= 'ゖ') lower = (char)(lower + 0x60);
                folded.Append(byHand.GetValueOrDefault(lower, lower.ToString()));
            }

            return folded.ToString();
        }

        string Fold(char character)
        {
            var folded = Once(character);
            while (true)
            {
                var again = string.Concat(folded.Select(part => part < 0x80 ? char.ToLowerInvariant(part).ToString() : Once(part)));
                if (again == folded) return folded;
                folded = again;
            }
        }

        StringBuilder text = new();
        foreach (var (from, to) in Ranges)
        {
            for (var code = from; code <= to; code++)
            {
                var character = (char)code;
                if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.OtherNotAssigned) continue;

                var folded = Fold(character);
                if (folded == character.ToString()) continue;

                // A spacing accent is a blank and a mark to Unicode. With the mark off it would be a blank, which it is not.
                if (folded.Contains(' ')) continue;

                text.Append(code.ToString("X4", CultureInfo.InvariantCulture)).Append('=').Append(folded).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The table is a file of the kernel's, and nothing reads the runtime's Unicode data when
    /// two names are compared. Here the file is written again from that data, by the rule its
    /// header states: a character's compatibility decomposition without its marks, in lower
    /// case, hiragana as katakana, and the letters written by hand. A difference is a line
    /// edited by hand, or a runtime whose Unicode data has a character the file lacks: the
    /// message prints the lines, and the file's are replaced on purpose or not at all.
    /// </summary>
    [TestMethod]
    public void The_table_is_Unicodes_decompositions_and_the_lines_written_by_hand()
    {
        var file = string.Join('\n', File.ReadAllLines(Path.Combine(RepositoryLayout.Root, "src", "CodoMetis.EFCore.SchemaKit", "Sql", "Tables", "NameFold.txt"))
            .Where(line => !line.StartsWith('#'))) + "\n";

        var written = Written();
        if (written != file)
        {
            var (had, has) = (file.Split('\n').ToHashSet(StringComparer.Ordinal), written.Split('\n').ToHashSet(StringComparer.Ordinal));
            Assert.Fail($"The file has {had.Except(has).Count()} lines the rule does not write: {string.Join(" ", had.Except(has).Take(20))}\n"
                        + $"The rule writes {has.Except(had).Count()} lines the file lacks: {string.Join(" ", has.Except(had).Take(20))}\n"
                        + (has.SetEquals(had) ? "The lines are in another order." : ""));
        }

        // What is compared is what the assembly holds.
        Assert.AreEqual(written.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length, NameFold.Lines.Count);
        foreach (var line in written.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Assert.AreEqual(line[5..], NameFold.Lines[(char)ushort.Parse(line[..4], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)], line);
    }

    /// <summary>
    /// What a line writes is written no further: folded a second time it is itself, so two names
    /// are compared after one pass. And no line writes a blank, which a name's trailing blanks
    /// would then be taken for.
    /// </summary>
    [TestMethod]
    public void What_a_line_writes_is_written_no_further()
    {
        Assert.IsTrue(NameFold.Lines.Count > 1000, "The premise: the table was read.");

        foreach (var (character, written) in NameFold.Lines)
        {
            Assert.AreEqual(written, NameFold.Fold(written), $"U+{(int)character:X4}");
            Assert.IsFalse(written.Contains(' '), $"U+{(int)character:X4}");
            Assert.IsTrue(character >= 0x80, $"U+{(int)character:X4}: the letters of ASCII are the code's.");
        }
    }
}
