using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What the verifier reads a storage parameter's text as, without a server (#295). Each row is
/// a rule the server was asked about; <c>What_is_read_of_a_storage_parameter_is_what_the_server_makes_of_it</c>
/// asks it again, on a live one, for every parameter and many more texts.
/// </summary>
[TestClass]
public sealed class PgStorageParameterTests
{
    [TestMethod]
    // A number as it is, with blanks around it and a plus sign.
    [DataRow("fillfactor", "70", "70"), DataRow("fillfactor", " 70", "70"), DataRow("fillfactor", "70\n", "70"), DataRow("fillfactor", "\t+70 ", "70")]
    // A zero in front is octal, 0x hexadecimal: 070 is 56 to the server and not 70.
    [DataRow("fillfactor", "070", "56"), DataRow("fillfactor", "0106", "70"), DataRow("fillfactor", "0x46", "70"), DataRow("fillfactor", "0X46", "70")]
    [DataRow("pages_per_range", "010", "8"), DataRow("pages_per_range", "0", "0"), DataRow("gin_pending_list_limit", "+0100", "64")]
    // What the server takes and no rule here reads, and what the server refuses: neither is a number.
    [DataRow("fillfactor", "69.6", null), DataRow("fillfactor", "7e1", null), DataRow("fillfactor", "0b1000110", null)]
    [DataRow("fillfactor", "08", null), DataRow("fillfactor", "0x", null), DataRow("fillfactor", "", null), DataRow("fillfactor", "+", null)]
    [DataRow("fillfactor", "-70", null), DataRow("fillfactor", "+ 70", null), DataRow("fillfactor", "7 0", null), DataRow("fillfactor", "70kB", null)]
    [DataRow("fillfactor", "99999999999999999999999999", null)]
    // A flag: 1 and 0, and whatever begins one of the six words and no other of them, in any case.
    [DataRow("deduplicate_items", "on", "on"), DataRow("deduplicate_items", "false", "off"), DataRow("fastupdate", "YES", "on"), DataRow("autosummarize", "No", "off")]
    [DataRow("deduplicate_items", "1", "on"), DataRow("deduplicate_items", "0", "off"), DataRow("deduplicate_items", "t", "on"), DataRow("deduplicate_items", "F", "off")]
    [DataRow("deduplicate_items", "of", "off"), DataRow("deduplicate_items", "n", "off"), DataRow("deduplicate_items", "y", "on")]
    [DataRow("deduplicate_items", "o", null), DataRow("deduplicate_items", "", null), DataRow("deduplicate_items", " on", null), DataRow("deduplicate_items", "01", null)]
    [DataRow("deduplicate_items", "onn", null), DataRow("deduplicate_items", "auto", null)]
    // Buffering's three words, in any case and whole.
    [DataRow("buffering", "AUTO", "auto"), DataRow("buffering", "on", "on"), DataRow("buffering", "Off", "off"), DataRow("buffering", "au", null), DataRow("buffering", "true", null)]
    // A parameter the package does not declare is its text.
    [DataRow("something_else", "070", "070")]
    public void A_parameters_text_is_read_as_the_server_reads_it_or_not_at_all(string name, string text, string? expected)
        => Assert.AreEqual(expected, PgStorageParameters.Read(name, text));

    /// <summary>What a difference shows: the reading, with the catalog's text beside it where a number was written otherwise.</summary>
    [TestMethod]
    [DataRow("fillfactor", "70", "fillfactor=70")]
    [DataRow("fillfactor", "070", "fillfactor=56 (written 070)")]
    [DataRow("fillfactor", "69.6", "fillfactor=69.6 (not read)")]
    [DataRow("deduplicate_items", "false", "deduplicate_items=off")]
    [DataRow("buffering", "AUTO", "buffering=auto")]
    public void A_parameter_is_shown_as_it_is_read(string name, string text, string expected)
        => Assert.AreEqual(expected, PgStorageParameters.Shown(name, text));
}
