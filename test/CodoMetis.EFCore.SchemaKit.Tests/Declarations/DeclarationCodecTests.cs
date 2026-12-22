using System.Globalization;
using System.Text.Json;
using System.Reflection;
using System.Text.Json.Nodes;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Declarations;

/// <summary>
/// The stored form of a declaration and the rule that keeps it honest: a value that goes into a
/// snapshot comes out of it the same, and what cannot be read as it was written is refused.
/// </summary>
[TestClass]
public sealed class DeclarationCodecTests
{
    /// <summary>A declaration made of one function, for the writer's own rules.</summary>
    private sealed record Written(Action<SchemaJsonWriter> Content) : ISchemaObject
    {
        public string Owner => "Test.Written";
        public string Kind => "written";
        public string? Name => null;
        public int Epoch => 1;
        public void Write(SchemaJsonWriter writer) => Content(writer);
    }

    private static string Json(Action<SchemaJsonWriter> content) => DeclarationCodec.Value(new Written(content));

    private static TestGuard RoundTrip(TestGuard declaration)
        => DeclarationCodec.Read<TestGuard>(DeclarationCodec.Key(declaration), DeclarationCodec.Value(declaration));

    private static string Edit(ISchemaObject declaration, Action<JsonObject> edit)
    {
        var json = JsonNode.Parse(DeclarationCodec.Value(declaration))!.AsObject();
        edit(json);
        return json.ToJsonString();
    }

    public static IEnumerable<object[]> Declarations =>
    [
        [new TestGuard.Unique([new GuardKey("Email")])],
        [new TestGuard.Unique([new GuardKey("Email")]) { NullsDistinct = false }],
        [new TestGuard.Unique([new GuardKey("Email", Descending: true), new GuardKey("Name")]) { Name = "ux", Epoch = 2 }],
        [new TestGuard.Unique([]) { Include = ["A", "B"], FillFactor = 0 }],
        [new TestGuard.Unique([new GuardKey("A")]) { FillFactor = 70, Concurrently = true }],
        [new TestGuard.Unique([new GuardKey("A")]) { Where = new GuardFilter("{A} <> 'it''s' AND \"B\" && {C}") }],
        [new TestGuard.Unique([new GuardKey("A")]) { Name = "naïve \"name\" \\ 名前", Where = new GuardFilter("") }],
        [new TestGuard.Unique([new GuardKey("A")]) { Where = new GuardFilter("\u0001\t\u007F\u2028\u0378\uA7DB\U0001F600") }],
        [new TestGuard.Trigger("Path")],
        [new TestGuard.Trigger("Path") { Name = "tr_path", Epoch = 7 }],
    ];

    [TestMethod]
    [DynamicData(nameof(Declarations))]
    public void A_declaration_reads_back_as_the_value_it_was(TestGuard declaration)
    {
        var read = RoundTrip(declaration);

        Assert.AreEqual(declaration, read);
        Assert.AreEqual(DeclarationCodec.Value(declaration), DeclarationCodec.Value(read), "Storing what was read must write the same text, or every Redeclare would rewrite the snapshot.");
        Assert.AreEqual(DeclarationCodec.Key(declaration), DeclarationCodec.Key(read));
    }

    // ---- the omitted-default rule ---------------------------------------------------------------------

    /// <summary>
    /// The prototype wrote with "omit defaults" and lost <c>"nullsDistinct":false</c>; its reader
    /// took the constructor's default, <c>true</c>, and a NULLS NOT DISTINCT index came back as a
    /// plain unique one. Here nothing is omitted but a null, so every value that is a default
    /// somewhere has to be in the text.
    /// </summary>
    [TestMethod]
    public void A_value_that_is_its_types_default_is_written()
    {
        var json = DeclarationCodec.Value(new TestGuard.Unique([new GuardKey("A")]) { NullsDistinct = false, FillFactor = 0 });

        StringAssert.Contains(json, "\"nullsDistinct\":false");
        StringAssert.Contains(json, "\"descending\":false");
        StringAssert.Contains(json, "\"include\":[]");
        StringAssert.Contains(json, "\"fillFactor\":0");
        StringAssert.Contains(json, "\"concurrently\":false");
    }

    /// <summary>
    /// Held for the writer as a whole, so that it stays true of a method added later: every method
    /// that is not <c>Optional…</c> writes its property when handed the default of its type.
    /// </summary>
    [TestMethod]
    public void Every_writer_method_that_is_not_optional_writes_a_default()
    {
        var methods = typeof(SchemaJsonWriter).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && !m.Name.StartsWith("Optional", StringComparison.Ordinal))
            .ToList();
        Assert.IsTrue(methods.Count >= 6, "Found almost no writer methods: the check would pass on nothing.");

        foreach (var method in methods)
        {
            var json = Json(writer =>
            {
                var generic = method.IsGenericMethodDefinition ? method.MakeGenericMethod(typeof(string)) : method;
                var arguments = generic.GetParameters().Select(p => p.Name == "name" ? "p" : Default(p.ParameterType)).ToArray();
                generic.Invoke(writer, arguments);
            });

            StringAssert.Contains(json, "\"p\":", $"SchemaJsonWriter.{method.Name} left out a default value.");
        }
    }

    /// <summary>
    /// The same for the <c>Optional…</c> methods, found like the others and named nowhere (#455):
    /// handed null, one writes nothing, and handed the default of its type it writes that. A
    /// <c>false</c>, a zero, an empty text or an empty object is a value, and absent is null alone.
    /// </summary>
    [TestMethod]
    public void Every_optional_writer_method_writes_nothing_for_null_and_its_types_default_otherwise()
    {
        var methods = typeof(SchemaJsonWriter).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.Name.StartsWith("Optional", StringComparison.Ordinal))
            .ToList();
        Assert.IsTrue(methods.Count >= 6, "Found almost no optional writer methods: the check would pass on nothing.");

        var nothing = Json(_ => { });

        foreach (var method in methods)
        {
            var generic = method.IsGenericMethodDefinition ? method.MakeGenericMethod(typeof(string)) : method;
            var parameters = generic.GetParameters();
            Assert.AreEqual(
                1, parameters.Count(IsValue), $"SchemaJsonWriter.{method.Name} has no value, or more than one: say here which of them can be null.");

            Assert.AreEqual(nothing, Written(p => IsValue(p) ? null : Default(p.ParameterType)), $"SchemaJsonWriter.{method.Name} wrote something for null.");

            var written = Written(p => Default(Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType));
            StringAssert.Contains(written, "\"p\":", $"SchemaJsonWriter.{method.Name} left out a default value.");
            Assert.IsFalse(written.Contains("\"p\":null", StringComparison.Ordinal), $"SchemaJsonWriter.{method.Name} wrote a default value as null: {written}");

            string Written(Func<ParameterInfo, object?> argument)
                => Json(writer => generic.Invoke(writer, [.. parameters.Select(p => p.Name == "name" ? "p" : argument(p))]));
        }

        // What is neither the property's name nor how a nested object is written.
        static bool IsValue(ParameterInfo parameter) => parameter.Name != "name" && !typeof(Delegate).IsAssignableFrom(parameter.ParameterType);
    }

    /// <summary>The default of a parameter's type, for a writer method found by reflection.</summary>
    private static object Default(Type type)
        => type == typeof(string) ? ""
            : type == typeof(IEnumerable<string>) ? Array.Empty<string>()
            // A template has no default: it holds at least one segment.
            : type == typeof(SqlTemplate) ? SqlTemplate.FromPlaceholders("x")
            : type == typeof(Action<SchemaJsonWriter>) ? new Action<SchemaJsonWriter>(_ => { })
            : type == typeof(Action<SchemaJsonWriter, string>) ? new Action<SchemaJsonWriter, string>((_, _) => { })
            : Activator.CreateInstance(type)!;

    /// <summary>The text itself, for five of them. That it holds for each is the test above.</summary>
    [TestMethod]
    public void An_optional_writer_method_writes_nothing_for_null_and_the_value_otherwise()
    {
        Assert.AreEqual("""{"$kind":"written","v":3,"r":1}""", Json(w =>
        {
            w.OptionalString("s", null);
            w.OptionalBoolean("b", null);
            w.OptionalInt32("i", null);
            w.OptionalInt64("l", null);
            w.OptionalObject<string>("o", null, (_, _) => { });
        }));
        Assert.AreEqual("""{"$kind":"written","v":3,"r":1,"s":"","b":false,"i":0,"l":0,"o":{}}""", Json(w =>
        {
            w.OptionalString("s", "");
            w.OptionalBoolean("b", false);
            w.OptionalInt32("i", 0);
            w.OptionalInt64("l", 0);
            w.OptionalObject("o", "", (_, _) => { });
        }));
    }

    /// <summary>The reader has a method for each of the writer's, under the same name: nothing can be written that cannot be read.</summary>
    [TestMethod]
    public void The_reader_has_a_method_for_every_method_of_the_writer()
    {
        static List<string> Names(Type type) => [.. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName).Select(m => m.Name).Order(StringComparer.Ordinal)];

        CollectionAssert.AreEqual(Names(typeof(SchemaJsonWriter)), Names(typeof(SchemaJsonReader)));
    }

    /// <summary>
    /// Held for the reader as a whole, as the omitted-default rule is for the writer: asked for a
    /// property that is not there, a method that is not <c>Optional…</c> refuses and an
    /// <c>Optional…</c> one answers null. None makes a value up.
    /// </summary>
    [TestMethod]
    public void Every_reader_method_refuses_a_property_that_is_not_there_or_answers_null()
    {
        var methods = typeof(SchemaJsonReader).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .ToList();
        Assert.IsTrue(methods.Count >= 11, "Found almost no reader methods: the check would pass on nothing.");

        using var document = JsonDocument.Parse("{}");

        foreach (var method in methods)
        {
            var generic = method.IsGenericMethodDefinition ? method.MakeGenericMethod(typeof(string)) : method;
            var arguments = generic.GetParameters().Select(p => p.Name == "name" ? "p" : Argument(p.ParameterType)).ToArray();
            var reader = new SchemaJsonReader(document.RootElement, "K");

            if (method.Name.StartsWith("Optional", StringComparison.Ordinal))
            {
                Assert.IsNull(generic.Invoke(reader, arguments), $"SchemaJsonReader.{method.Name} made up a value for a property that was not written.");
            }
            else
            {
                var error = Assert.ThrowsExactly<TargetInvocationException>(
                    () => generic.Invoke(reader, arguments), $"SchemaJsonReader.{method.Name} made up a value for a property that was not written.");
                Assert.IsInstanceOfType<InvalidOperationException>(error.InnerException);
                StringAssert.Contains(error.InnerException.Message, "The declaration 'K' has no 'p'", $"SchemaJsonReader.{method.Name}");
            }
        }

        static object Argument(Type type)
            => type == typeof(Func<SchemaJsonReader, string>) ? new Func<SchemaJsonReader, string>(_ => "made up")
                : throw new NotSupportedException($"No argument for a parameter of type {type}: add one, so the new reader method is covered.");
    }

    [TestMethod]
    public void A_property_that_was_not_written_is_not_given_a_default()
    {
        var declaration = new TestGuard.Unique([new GuardKey("A")]) { NullsDistinct = false };
        var edited = Edit(declaration, json => json.Remove("nullsDistinct"));

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("CodoMetis:Test.Guard:0", edited));

        StringAssert.Contains(error.Message, "has no 'nullsDistinct'");
    }

    [TestMethod]
    public void An_optional_property_that_was_not_written_reads_as_null()
    {
        var read = (TestGuard.Unique)RoundTrip(new TestGuard.Unique([new GuardKey("A")]));

        Assert.IsNull(read.FillFactor);
        Assert.IsNull(read.Where);
        Assert.IsNull(read.Name);
    }

    // ---- what cannot be read as it was written is refused ---------------------------------------------

    [TestMethod]
    public void A_property_the_declaration_does_not_read_is_refused()
    {
        var declaration = new TestGuard.Trigger("Path");

        var top = Assert.ThrowsExactly<InvalidOperationException>(
            () => DeclarationCodec.Read<TestGuard>("K", Edit(declaration, json => json["deferrable"] = true)));
        StringAssert.Contains(top.Message, "a property 'deferrable' that the package owning it does not read");

        var nested = Assert.ThrowsExactly<InvalidOperationException>(
            () => DeclarationCodec.Read<TestGuard>("K", Edit(
                new TestGuard.Unique([new GuardKey("A")]),
                json => json["keys"]![0]!["opclass"] = "text_pattern_ops")));
        StringAssert.Contains(nested.Message, "'K.keys[0]' has a property 'opclass'");
    }

    private const string NoVersion = "A format version is a whole number, written as its digits: the snapshot was edited by hand or is damaged.";

    /// <summary>
    /// Each is refused, and told what it is: only a higher version was written by a newer package,
    /// and only for that one is updating the answer. A whole number no <c>int</c> holds is higher
    /// or lower like any other, and <c>3.0</c> and <c>3e0</c> are whole numbers that are not
    /// written as their digits (#456).
    /// </summary>
    [TestMethod]
    [DataRow("4", "The snapshot was written by a newer SchemaKit")]
    [DataRow("2147483648", "The snapshot was written by a newer SchemaKit")]
    [DataRow("99999999999", "The snapshot was written by a newer SchemaKit")]
    [DataRow("99999999999999999999999999", "The snapshot was written by a newer SchemaKit")]
    [DataRow("2", "That is the format of 11.0.0-preview.1, which this version does not read: it kept SQL as one string")]
    [DataRow("1", "That is an older format, which this version does not read")]
    [DataRow("0", "That is an older format")]
    [DataRow("-1", "That is an older format")]
    [DataRow("-99999999999", "That is an older format")]
    [DataRow(null, NoVersion)]
    [DataRow("\"3\"", NoVersion)]
    [DataRow("2.5", NoVersion)]
    [DataRow("3.0", NoVersion)]
    [DataRow("3e0", NoVersion)]
    [DataRow("1e30", NoVersion)]
    [DataRow("true", NoVersion)]
    [DataRow("null", NoVersion)]
    [DataRow("[3]", NoVersion)]
    public void A_format_version_this_version_does_not_know_is_refused(string? version, string reason)
    {
        var edited = Edit(new TestGuard.Trigger("Path"), json =>
        {
            if (version is null) json.Remove("v"); else json["v"] = JsonNode.Parse(version);
        });
        if (version is not null) StringAssert.Contains(edited, $"\"v\":{version},", "The premise: the version is in the stored text as the row has it.");

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", edited));

        StringAssert.Contains(error.Message, $"The annotation 'K' has the format version {version ?? "none"}; this version of SchemaKit reads 3. {reason}");
        Assert.AreEqual(reason.Contains("newer", StringComparison.Ordinal), error.Message.Contains("Update the package", StringComparison.Ordinal),
            "Only a higher version was written by a newer package.");
        Assert.AreEqual(version == "2", error.Message.Contains("scaffold them again", StringComparison.Ordinal),
            "Only the preview's format is one to scaffold again.");
        Assert.AreEqual(reason == NoVersion, error.Message.Contains("edited by hand or is damaged", StringComparison.Ordinal),
            "Only what is no version was edited by hand.");
    }

    /// <summary>
    /// JSON allows it and the reader would take the second value. Which of the two the snapshot
    /// meant is not known, so neither is taken.
    /// </summary>
    [TestMethod]
    [DataRow("""{"$kind":"unique","v":3,"r":1,"keys":[],"nullsDistinct":false,"nullsDistinct":true,"include":[],"concurrently":false}""", "'K' has the property 'nullsDistinct' twice")]
    [DataRow("""{"$kind":"unique","v":3,"r":1,"keys":[],"nullsDistinct":true,"nullsDistinct":true,"include":[],"concurrently":false}""", "'K' has the property 'nullsDistinct' twice")]
    [DataRow("""{"$kind":"unique","v":3,"v":3,"r":1,"keys":[],"nullsDistinct":true,"include":[],"concurrently":false}""", "'K' has the property 'v' twice")]
    [DataRow("""{"$kind":"unique","v":3,"r":1,"keys":[{"column":"A","descending":false},{"column":"B","column":"C","descending":false}],"nullsDistinct":true,"include":[],"concurrently":false}""", "'K.keys[1]' has the property 'column' twice")]
    [DataRow("""{"$kind":"unique","v":3,"r":1,"keys":[],"nullsDistinct":true,"include":[],"where":{"template":"a","template":"b"},"concurrently":false}""", "'K.where' has the property 'template' twice")]
    public void A_property_that_is_stored_twice_is_refused(string value, string message)
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", value));

        StringAssert.Contains(error.Message, message);
        StringAssert.Contains(error.Message, "edited by hand or is damaged");
    }

    /// <summary>The same value with each property once is read: the rows above are refused for the repetition alone.</summary>
    [TestMethod]
    public void The_value_the_repetitions_are_made_from_is_read()
    {
        var read = DeclarationCodec.Read<TestGuard>(
            "K", """{"$kind":"unique","v":3,"r":1,"keys":[{"column":"A","descending":false}],"nullsDistinct":true,"include":[],"where":{"template":"a"},"concurrently":false}""");

        Assert.AreEqual(new TestGuard.Unique([new GuardKey("A")]) { Where = new GuardFilter("a") }, read);
    }

    [TestMethod]
    [DataRow("not json"), DataRow("[]"), DataRow("\"text\""), DataRow("")]
    public void A_value_that_is_not_a_json_object_is_refused(string value)
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", value));

        StringAssert.Contains(error.Message, "is not a SchemaKit declaration");
    }

    [TestMethod]
    public void A_property_of_the_wrong_type_is_refused()
    {
        var declaration = new TestGuard.Unique([new GuardKey("A")]);

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", Edit(declaration, j => j["nullsDistinct"] = "no"))).Message,
            "'nullsDistinct' that is not true or false");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", Edit(declaration, j => j["fillFactor"] = 1.5))).Message,
            "'fillFactor' that is not a whole number");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", Edit(declaration, j => j["include"] = new JsonArray(1)))).Message,
            "'include' that is not a list of strings");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", Edit(declaration, j => j["where"] = null))).Message,
            "'where' that is not an object");
    }

    // ---- a whole number of 32 bits ---------------------------------------------------------------------

    /// <summary>
    /// What a refusal says a number has to be, built from the type's own ends: the reader has the
    /// digits written out, and a digit that is wrong there fails here.
    /// </summary>
    private static string WholeNumber(long from, long to)
        => string.Create(CultureInfo.InvariantCulture, $"a whole number from {from} to {to}, written as its digits");

    /// <summary>
    /// Each is refused, and told what is true of it (#448): a number past an end of an <c>int</c>
    /// is a whole number, and so is one written with a fraction of zero or an exponent, so "not
    /// a whole number" said the opposite of what is wrong with it. The optional property of a
    /// declaration and the epoch, which the codec reads as a required one, refuse alike.
    /// </summary>
    [TestMethod]
    [DataRow("1.5")]
    [DataRow("-0.5")]
    [DataRow("1.0")]
    [DataRow("1e2")]
    [DataRow("1E+2")]
    [DataRow("2147483648")]
    [DataRow("-2147483649")]
    [DataRow("99999999999")]
    [DataRow("-99999999999")]
    [DataRow("1e30")]
    [DataRow("2147483647.5")]
    public void A_number_that_is_no_whole_number_of_32_bits_is_refused_with_the_range_and_the_form(string stored)
    {
        foreach (var property in new[] { "fillFactor", "r" })
        {
            var edited = Edit(new TestGuard.Unique([new GuardKey("A")]) { FillFactor = 70 }, json => json[property] = JsonNode.Parse(stored));
            StringAssert.Contains(edited, $"\"{property}\":{stored}", "The premise: the number is in the stored text as the row has it.");

            var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", edited));

            Assert.AreEqual(
                $"The declaration 'K' has a '{property}' that is not a whole number from -2147483648 to 2147483647, written as its digits.",
                error.Message);
            StringAssert.Contains(error.Message, WholeNumber(int.MinValue, int.MaxValue), "The range is the type's.");
        }
    }

    /// <summary>The ends the refusal names are numbers the reader takes: the range is said as it is, not one short.</summary>
    [TestMethod]
    [DataRow(int.MinValue, "-2147483648")]
    [DataRow(int.MaxValue, "2147483647")]
    public void A_number_at_an_end_of_the_range_the_refusal_names_is_read(int number, string stored)
    {
        var declaration = new TestGuard.Unique([new GuardKey("A")]) { FillFactor = number };

        StringAssert.Contains(DeclarationCodec.Value(declaration), $"\"fillFactor\":{stored},");
        Assert.AreEqual(declaration, RoundTrip(declaration));
    }

    // ---- a whole number of 64 bits ---------------------------------------------------------------------

    /// <summary>Each end of the type, zero, and the first number past each end of an <c>int</c>.</summary>
    public static IEnumerable<object[]> Longs =>
    [
        [long.MinValue, "-9223372036854775808"],
        [long.MaxValue, "9223372036854775807"],
        [0L, "0"],
        [int.MaxValue + 1L, "2147483648"],
        [int.MinValue - 1L, "-2147483649"],
    ];

    /// <summary>
    /// As JSON writes an integer: its digits, a minus sign for a negative one, no quotes and no
    /// exponent. And read back as the number it was, where a reader that went through a
    /// <c>double</c> would round each end of the type.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Longs))]
    public void A_number_of_64_bits_is_stored_as_its_digits_and_reads_back_as_the_number_it_was(long number, string digits)
    {
        var declaration = new TestSequence(number, number) { MinValue = number, MaxValue = number };

        var value = DeclarationCodec.Value(declaration);
        Assert.AreEqual(
            $$"""{"$kind":"sequence","v":3,"r":1,"start":{{digits}},"increment":{{digits}},"minValue":{{digits}},"maxValue":{{digits}}}""",
            value);

        var read = DeclarationCodec.Read<TestSequence>(DeclarationCodec.Key(declaration), value);
        Assert.AreEqual(declaration, read);
        Assert.AreEqual(value, DeclarationCodec.Value(read), "Storing what was read must write the same text, or every Redeclare would rewrite the snapshot.");
        Assert.AreEqual(DeclarationCodec.Key(declaration), DeclarationCodec.Key(read));
    }

    /// <summary>
    /// The two numbers at each end of the type are one <c>double</c>. Written or hashed through
    /// one, two declarations would be one key, and the second would be refused as declared twice.
    /// </summary>
    [TestMethod]
    public void Two_numbers_a_double_cannot_tell_apart_are_two_declarations()
    {
        foreach (var (one, other) in new[] { (long.MaxValue, long.MaxValue - 1), (long.MinValue, long.MinValue + 1) })
        {
            Assert.AreEqual((double)one, (double)other, "The premise: a double holds 53 bits of a whole number.");

            Assert.AreNotEqual(DeclarationCodec.Key(new TestSequence(one, 1)), DeclarationCodec.Key(new TestSequence(other, 1)));
            Assert.AreNotEqual(DeclarationCodec.Value(new TestSequence(1, 1) { MaxValue = one }), DeclarationCodec.Value(new TestSequence(1, 1) { MaxValue = other }));

            var read = DeclarationCodec.Read<TestSequence>("K", DeclarationCodec.Value(new TestSequence(other, 1) { MinValue = other }));
            Assert.AreEqual(other, read.Start);
            Assert.AreEqual(other, read.MinValue);
        }
    }

    /// <summary>
    /// The stored text is the same whatever the thread's culture writes a number as: a key is a
    /// hash over it. The culture here writes a minus as U+2212, as Swedish and Norwegian do.
    /// </summary>
    [TestMethod]
    public void A_number_is_written_and_read_the_same_under_a_culture_that_writes_numbers_otherwise()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "\u2212";
        culture.NumberFormat.NumberGroupSeparator = ".";
        culture.NumberFormat.NumberDecimalSeparator = ",";

        var declaration = new TestSequence(long.MinValue, -1) { MinValue = int.MinValue - 1L, MaxValue = 1_000_000 };
        var invariant = DeclarationCodec.Value(declaration);
        var key = DeclarationCodec.Key(declaration);

        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            Assert.AreEqual("\u22129223372036854775808", long.MinValue.ToString(), "The premise: the culture writes a number as no JSON has it.");

            Assert.AreEqual(
                """{"$kind":"sequence","v":3,"r":1,"start":-9223372036854775808,"increment":-1,"minValue":-2147483649,"maxValue":1000000}""",
                DeclarationCodec.Value(declaration));
            Assert.AreEqual(invariant, DeclarationCodec.Value(declaration));
            Assert.AreEqual(key, DeclarationCodec.Key(declaration));
            Assert.AreEqual(declaration, DeclarationCodec.Read<TestSequence>(key, invariant));
            Assert.AreEqual("""{"$kind":"written","v":3,"r":1,"i":-2147483648}""", Json(w => w.Int32("i", int.MinValue)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    /// <summary>
    /// Read as the nearest number a <c>long</c> holds, each would be another sequence than the
    /// snapshot's: a fraction cut off, a number past the type's end held to the end. A number
    /// written with a fraction of zero or an exponent is none this writer wrote, and is refused
    /// with them. The required property and the optional one refuse alike. The refusal says the
    /// range: the largest number of 64 bits without a sign is a whole number of 64 bits too, and
    /// is none a <c>long</c> holds.
    /// </summary>
    [TestMethod]
    [DataRow("1.5")]
    [DataRow("-0.5")]
    [DataRow("1.0")]
    [DataRow("1e2")]
    [DataRow("1E+2")]
    [DataRow("9223372036854775808")]
    [DataRow("-9223372036854775809")]
    [DataRow("18446744073709551615")]
    [DataRow("1e30")]
    [DataRow("9223372036854775807.5")]
    public void A_number_that_is_no_whole_number_of_64_bits_is_refused(string stored)
    {
        foreach (var property in new[] { "start", "maxValue" })
        {
            var edited = Edit(new TestSequence(1, 1) { MinValue = 1, MaxValue = 1 }, json => json[property] = JsonNode.Parse(stored));
            StringAssert.Contains(edited, $"\"{property}\":{stored}", "The premise: the number is in the stored text as the row has it.");

            var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestSequence>("K", edited));

            Assert.AreEqual(
                $"The declaration 'K' has a '{property}' that is not a whole number from -9223372036854775808 to 9223372036854775807, written as its digits.",
                error.Message);
            StringAssert.Contains(error.Message, WholeNumber(long.MinValue, long.MaxValue), "The range is the type's.");
        }
    }

    [TestMethod]
    [DataRow("\"5\"")]
    [DataRow("\"\"")]
    [DataRow("true")]
    [DataRow("null")]
    [DataRow("[5]")]
    [DataRow("{}")]
    public void A_value_that_is_no_number_is_refused_where_a_number_of_64_bits_is_read(string stored)
    {
        foreach (var property in new[] { "start", "maxValue" })
        {
            var edited = Edit(new TestSequence(1, 1) { MinValue = 1, MaxValue = 1 }, json => json[property] = JsonNode.Parse(stored));

            var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestSequence>("K", edited));

            Assert.AreEqual($"The declaration 'K' has a '{property}' that is not a whole number.", error.Message);
        }
    }

    /// <summary>The reader has no default for either: zero is a start like any other, and no bound is not a bound of zero.</summary>
    [TestMethod]
    public void A_number_of_64_bits_that_was_not_written_is_refused_where_it_is_required_and_null_where_it_is_optional()
    {
        var bounded = new TestSequence(5, 2) { MinValue = 0, MaxValue = 0 };
        StringAssert.Contains(DeclarationCodec.Value(bounded), "\"minValue\":0,\"maxValue\":0", "Zero is written: it is a bound.");

        foreach (var required in new[] { "start", "increment" })
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(
                () => DeclarationCodec.Read<TestSequence>("K", Edit(bounded, json => json.Remove(required))));
            StringAssert.Contains(error.Message, $"The declaration 'K' has no '{required}'");
        }

        var unbounded = new TestSequence(5, 2);
        Assert.AreEqual("""{"$kind":"sequence","v":3,"r":1,"start":5,"increment":2}""", DeclarationCodec.Value(unbounded));

        var read = DeclarationCodec.Read<TestSequence>("K", DeclarationCodec.Value(unbounded));
        Assert.IsNull(read.MinValue);
        Assert.IsNull(read.MaxValue);
        Assert.AreNotEqual(DeclarationCodec.Key(unbounded), DeclarationCodec.Key(bounded));
    }

    // ---- the writer's own rules ------------------------------------------------------------------------

    [TestMethod]
    [DataRow("$kind"), DataRow("v"), DataRow("r"), DataRow("name")]
    public void A_declaration_cannot_write_a_property_the_kernel_writes(string name)
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Json(w => w.String(name, "x")));

        StringAssert.Contains(error.Message, $"wrote a property named '{name}'");
    }

    [TestMethod]
    public void A_nested_object_may_use_the_names_the_kernel_reserves_at_the_top()
        => Assert.AreEqual(
            """{"$kind":"written","v":3,"r":1,"key":{"name":"x","v":1}}""",
            Json(w => w.Object("key", k => { k.String("name", "x"); k.Int32("v", 1); })));

    [TestMethod]
    public void A_property_cannot_be_written_twice()
    {
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Json(w => { w.String("a", "1"); w.Boolean("a", true); })).Message,
            "wrote the property 'a' twice");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Json(w => { w.String("a", "1"); w.Operational.String("a", "2"); })).Message,
            "wrote the property 'a' twice");
    }

    [TestMethod]
    public void An_operator_stays_readable_in_the_stored_text()
        => Assert.AreEqual(
            """{"$kind":"written","v":3,"r":1,"op":"&&","text":"a < b > 'c' + \"d\""}""",
            Json(w => { w.String("op", "&&"); w.String("text", "a < b > 'c' + \"d\""); }));

    // ---- SQL is stored as segments ---------------------------------------------------------------------

    private static readonly SqlTemplate Mixed = SqlTemplate.Of(
    [
        new SqlSegment.Text("lower("), new SqlSegment.Column("Email.Value"), new SqlSegment.Text(") = 'a{b}' AND "), new SqlSegment.Raw("x > \"y\""),
    ]);

    /// <summary>
    /// The form of SQL in a snapshot: a string is text a package wrote, and a column and SQL
    /// written by hand are each an object with the one property of their kind. It is a file format.
    /// </summary>
    [TestMethod]
    public void A_template_is_stored_as_its_segments()
    {
        Assert.AreEqual(
            """{"$kind":"written","v":3,"r":1,"sql":["lower(",{"col":"Email.Value"},") = 'a{b}' AND ",{"raw":"x > \"y\""}]}""",
            Json(w => { w.Template("sql", Mixed); w.OptionalTemplate("none", null); }));

        Assert.AreEqual(Mixed, ReadTemplate("""{"sql":["lower(",{"col":"Email.Value"},") = 'a{b}' AND ",{"raw":"x > \"y\""}]}"""));
        Assert.IsNull(ReadTemplate("{}"));
    }

    /// <summary>
    /// A segment this version does not know is not left out: the SQL without it would be another
    /// condition. The preview's form, one string with placeholders, is among them.
    /// </summary>
    [TestMethod]
    [DataRow("""{"sql":"lower({A})"}""")]
    [DataRow("""{"sql":[]}""")]
    [DataRow("""{"sql":[""]}""")]
    [DataRow("""{"sql":[1]}""")]
    [DataRow("""{"sql":[null]}""")]
    [DataRow("""{"sql":[["x"]]}""")]
    [DataRow("""{"sql":[{}]}""")]
    [DataRow("""{"sql":[{"col":""}]}""")]
    [DataRow("""{"sql":[{"col":"a b"}]}""")]
    [DataRow("""{"sql":[{"col":1}]}""")]
    [DataRow("""{"sql":[{"raw":""}]}""")]
    [DataRow("""{"sql":[{"col":"A","raw":"x"}]}""")]
    [DataRow("""{"sql":[{"lit":"'x'"}]}""")]
    [DataRow("""{"sql":[{"Col":"A"}]}""")]
    public void A_template_in_another_shape_is_refused(string json)
        => StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => ReadTemplate(json)).Message, "'sql'");

    private static SqlTemplate? ReadTemplate(string json)
    {
        using var document = JsonDocument.Parse(json);
        return new SchemaJsonReader(document.RootElement, "K").OptionalTemplate("sql");
    }

    /// <summary>
    /// A lambda that is not bound makes its declaration one to hold until the model is finalized,
    /// wherever the declaration keeps it: in an operational property too, which the key leaves out
    /// and the stored value does not. Written with what binds it, the declaration is as any other.
    /// </summary>
    [TestMethod]
    public void A_lambda_that_is_not_bound_is_found_in_every_property_and_written_once_it_is_bound()
    {
        var lambda = Predicate.Of<Resolution.Person>(x => x.Name == null, Shipped.Spelling).Template;
        static SqlTemplate Bind(CodoMetis.EFCore.SchemaKit.Translation.Internal.UnboundLambda unbound)
            => CodoMetis.EFCore.SchemaKit.Metadata.Internal.DeclarationBinder.Bind(unbound, null!);

        var plain = new Written(w => w.Template("sql", lambda));
        var optional = new Written(w => w.OptionalTemplate("sql", lambda));
        var operational = new Written(w => { w.String("a", "x"); w.Operational.Template("sql", lambda); });
        var nested = new Written(w => w.Object("o", o => o.Template("sql", lambda)));

        foreach (var declaration in new[] { plain, optional, operational, nested })
        {
            Assert.IsTrue(DeclarationCodec.IsUnbound(declaration));
            StringAssert.Contains(DeclarationCodec.Value(declaration, Bind), """
                "sql":[{"col":"Name"}," IS NULL"]
                """.Trim());
            StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Value(declaration)).Message, "is not bound");
        }

        Assert.IsFalse(DeclarationCodec.IsUnbound(new Written(w => w.Template("sql", SqlTemplate.FromPlaceholders("{A}")))));
        Assert.AreEqual(DeclarationCodec.Key(new Written(w => w.String("a", "x"))), DeclarationCodec.Key(operational, Bind));
        StringAssert.Contains(DeclarationCodec.Describe(plain), "x => (x.Name == null)");
    }

    // ---- strings are written by one rule, on every runtime ---------------------------------------------

    [TestMethod]
    public void A_string_is_escaped_where_json_requires_it_and_nowhere_else()
    {
        static string Text(string value) => CanonicalJson.Quote(value, "p");

        Assert.AreEqual("\"a \\\" b \\\\ c\"", Text("a \" b \\ c"));
        Assert.AreEqual("\"\\b\\t\\n\\f\\r\"", Text("\b\t\n\f\r"));
        Assert.AreEqual("\"\\u0000\\u0001\\u000B\\u001F\"", Text("\0\u0001\u000B\u001F"));
        Assert.AreEqual("\" /<>&'+`\u007F\u0084\u0086\u00A0\u2027\u202A\uFEFF\uFFFF\"", Text(" /<>&'+`\u007F\u0084\u0086\u00A0\u2027\u202A\uFEFF\uFFFF"));
        Assert.AreEqual("\"\\u0085\\u2028\\u2029\"", Text("\u0085\u2028\u2029"), "C#'s other line terminators: EF Core writes the value into a string literal in the snapshot and does not escape them.");
        Assert.AreEqual("\"\U0001F600\U0010FFFF\"", Text("\U0001F600\U0010FFFF"));
    }

    /// <summary>
    /// The runtime's encoders escape what their Unicode tables do not know as assigned, so the
    /// text they write for one declaration changes with the runtime, and the key with it: .NET 9
    /// escaped 22 characters that .NET 10 writes as themselves. Here every character of the BMP is
    /// written as itself, the unassigned ones included, on every path a string takes into the
    /// stored form. The five the rule escapes above U+001F are in the test before this one.
    /// </summary>
    [TestMethod]
    public void Every_character_is_written_as_itself_whatever_the_runtime_knows_of_it()
    {
        var all = string.Concat(Enumerable.Range(0x20, 0x10000 - 0x20)
            .Where(c => c is not ('"' or '\\' or 0x85 or 0x2028 or 0x2029) && !char.IsSurrogate((char)c))
            .Select(c => (char)c)) + "\U0001F600";

        Assert.AreEqual(
            $$"""{"$kind":"written","v":3,"r":1,"a":"{{all}}","b":"{{all}}","c":["{{all}}"]}""",
            Json(w =>
            {
                w.String("a", all);
                w.OptionalString("b", all);
                w.Strings("c", [all]);
            }));

        // The kind and the name, which the kernel writes. U+0378 has never been assigned.
        var kind = "k\u0378\U0001F600";
        var shaped = new Shaped("A.B", kind, all, 1);
        Assert.AreEqual($$"""{"$kind":"{{kind}}","v":3,"r":1,"name":"{{all}}"}""", DeclarationCodec.Value(shaped));
        Assert.AreEqual(shaped.Name, JsonNode.Parse(DeclarationCodec.Value(shaped))!["name"]!.GetValue<string>(), "What was written must read back as the string it was.");
    }

    [TestMethod]
    public void A_string_that_is_not_well_formed_is_refused()
    {
        // Built here and not in a DataRow: an attribute's argument is stored as UTF-8, which has no
        // form for half a surrogate pair, so the test would be handed U+FFFD.
        foreach (var text in new[] { "\uD83D", "a\uDE00b", "\uDE00\uD83D", "ok \uD83D", "\uD83D\uD83D\uDE00" })
        {
            foreach (var write in new Action<SchemaJsonWriter>[]
                     {
                         w => w.String("p", text),
                         w => w.OptionalString("p", text),
                         w => w.Strings("p", ["fine", text]),
                     })
            {
                var error = Assert.ThrowsExactly<InvalidOperationException>(() => Json(write));
                StringAssert.Contains(error.Message, "'p' is not well-formed UTF-16");
            }

            // A name is hashed and not written for its key, so it is the value that refuses it; Declare asks for both.
            StringAssert.Contains(
                Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Value(new Shaped("A.B", "k", text, 1))).Message,
                "'name' is not well-formed UTF-16");
        }
    }

    [TestMethod]
    [DataRow("a b"), DataRow("a.b"), DataRow("größe"), DataRow("$x"), DataRow("a\"b"), DataRow("a-b")]
    public void A_property_name_is_made_of_ascii_letters_digits_and_underscores(string name)
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Json(w => w.Boolean(name, true)));
        StringAssert.Contains(error.Message, $"wrote a property named '{name}'. A property name is made of ASCII letters, digits and '_'");

        var nested = Assert.ThrowsExactly<InvalidOperationException>(() => Json(w => w.Object("o", o => o.Boolean(name, true))));
        StringAssert.Contains(nested.Message, "A property name is made of ASCII letters, digits and '_'");

        Assert.AreEqual("""{"$kind":"written","v":3,"r":1,"aZ_09":true}""", Json(w => w.Boolean("aZ_09", true)));
    }

    // ---- what a declaration must be --------------------------------------------------------------------

    private sealed record Shaped(string Owner, string Kind, string? Name, int Epoch) : ISchemaObject
    {
        public void Write(SchemaJsonWriter writer) { }
    }

    [TestMethod]
    [DataRow("", "k", null, 1, "has the owner ''")]
    [DataRow("A:B", "k", null, 1, "has the owner 'A:B'")]
    [DataRow("A B", "k", null, 1, "has the owner 'A B'")]
    [DataRow("A.B", "", null, 1, "has no kind")]
    [DataRow("A.B", "index\nx", "y", 1, "A kind holds no white space and no control character")]
    [DataRow("A.B", "index\nx", null, 1, "A kind holds no white space and no control character")]
    [DataRow("A.B", "a b", null, 1, "has the kind 'a b'")]
    [DataRow("A.B", "a\tb", "n", 1, "A kind holds no white space")]
    [DataRow("A.B", "a\u00A0b", null, 1, "A kind holds no white space")]
    [DataRow("A.B", "a\u0001", null, 1, "A kind holds no white space and no control character")]
    [DataRow("A.B", "a\u0085", null, 1, "A kind holds no white space and no control character")]
    [DataRow("A.B", "k", "", 1, "has an empty name")]
    [DataRow("A.B", "k", null, 0, "has the resolution epoch 0")]
    public void A_declaration_that_cannot_be_stored_is_refused(string owner, string kind, string? name, int epoch, string message)
    {
        var declaration = new Shaped(owner, kind, name, epoch);

        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Key(declaration)).Message, message);
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Value(declaration)).Message, message);
    }

    /// <summary>
    /// Why a kind is checked: a named declaration's key is over "name", the kind and the name, a
    /// line break between them. With a line break in the kind, two declarations had one key, and
    /// the store refused the second as declared twice.
    /// </summary>
    [TestMethod]
    public void A_kind_cannot_borrow_part_of_another_declarations_name()
    {
        var honest = new Shaped("A.B", "index", "x\ny", 1);

        Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Key(new Shaped("A.B", "index\nx", "y", 1)));
        StringAssert.StartsWith(DeclarationCodec.Key(honest), "CodoMetis:A.B:", "A name may hold a line break: it is the last part of the identity.");
        Assert.AreNotEqual(DeclarationCodec.Key(honest), DeclarationCodec.Key(new Shaped("A.B", "index", "x", 1)));
    }

    /// <summary>A reader that drops the header's name or epoch would store another declaration the next time.</summary>
    private sealed record Forgetful(string Column) : ISchemaDeclaration<Forgetful>
    {
        public static string OwnerId => "Test.Forgetful";
        public string Owner => OwnerId;
        public string Kind => "forgetful";
        public string? Name { get; init; }
        public int Epoch { get; init; } = 1;
        public void Write(SchemaJsonWriter writer) => writer.String("column", Column);
        public static Forgetful Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => new(reader.String("column"));
    }

    [TestMethod]
    public void A_reader_that_loses_the_name_or_the_epoch_is_refused()
    {
        var plain = new Forgetful("A");
        Assert.AreEqual(plain, DeclarationCodec.Read<Forgetful>("K", DeclarationCodec.Value(plain)));

        foreach (var declaration in new[] { plain with { Name = "n" }, plain with { Epoch = 2 } })
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<Forgetful>("K", DeclarationCodec.Value(declaration)));
            StringAssert.Contains(error.Message, "whose kind, name or epoch is not the one that was stored");
        }
    }

    /// <summary>A union whose reader answers one case whatever the header says.</summary>
    private sealed record Turncoat(string Column, bool Other = false) : ISchemaDeclaration<Turncoat>
    {
        public static string OwnerId => "Test.Turncoat";
        public string Owner => OwnerId;
        public string Kind => Other ? "other" : "one";
        public string? Name => null;
        public int Epoch => 1;
        public void Write(SchemaJsonWriter writer) => writer.String("column", Column);
        public static Turncoat Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => new(reader.String("column"));
    }

    [TestMethod]
    public void A_reader_that_returns_another_kind_is_refused()
    {
        var one = new Turncoat("A");
        Assert.AreEqual(one, DeclarationCodec.Read<Turncoat>("K", DeclarationCodec.Value(one)));

        var error = Assert.ThrowsExactly<InvalidOperationException>(
            () => DeclarationCodec.Read<Turncoat>("K", DeclarationCodec.Value(one with { Other = true })));

        StringAssert.Contains(error.Message, "whose kind, name or epoch is not the one that was stored");
    }

    /// <summary>
    /// A reader that takes a property and drops it. The reader has nothing unread, the header is
    /// intact, and the declaration is another one: the draft's lost unique index, on the way out
    /// of a snapshot.
    /// </summary>
    private sealed record Lossy(string Column, bool Unique = false) : ISchemaDeclaration<Lossy>
    {
        public static string OwnerId => "Test.Lossy";
        public string Owner => OwnerId;
        public string Kind => "lossy";
        public string? Name => null;
        public int Epoch => 1;

        public void Write(SchemaJsonWriter writer)
        {
            writer.String("column", Column);
            writer.Boolean("unique", Unique);
        }

        public static Lossy Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        {
            var column = reader.String("column");
            _ = reader.Boolean("unique");
            return new Lossy(column);
        }
    }

    [TestMethod]
    public void A_reader_that_drops_a_property_it_read_is_refused()
    {
        var plain = new Lossy("Code");
        var unique = new Lossy("Code", Unique: true);
        Assert.AreEqual(plain, DeclarationCodec.Read<Lossy>(DeclarationCodec.Key(plain), DeclarationCodec.Value(plain)));

        var key = DeclarationCodec.Key(unique);
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<Lossy>(key, DeclarationCodec.Value(unique)));

        StringAssert.Contains(error.Message, $"Lossy.Read built a declaration for the annotation '{key}' that is not the one that was stored");
        StringAssert.Contains(error.Message, "\"unique\":true");
        StringAssert.Contains(error.Message, "\"unique\":false");
    }

    [TestMethod]
    public void A_stored_declaration_that_could_not_have_been_stored_is_refused()
    {
        var edited = Edit(new TestGuard.Trigger("Path"), json => json["r"] = 0);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestGuard>("K", edited));

        StringAssert.Contains(error.Message, "has the resolution epoch 0");
    }

    // ---- what is operational stays out of the identity ---------------------------------------------------

    /// <summary>The same inside a nested object that is itself part of the identity: a key column's build option, say.</summary>
    [TestMethod]
    public void An_operational_property_of_a_nested_object_is_stored_and_stays_out_of_the_key()
    {
        static Written Key(bool? option) => new(w => w.Object("key", k =>
        {
            k.String("column", "A");
            k.Operational.OptionalBoolean("option", option);
        }));

        StringAssert.Contains(DeclarationCodec.Value(Key(true)), """{"column":"A","option":true}""");
        Assert.AreEqual(DeclarationCodec.Key(Key(null)), DeclarationCodec.Key(Key(true)));
    }

    /// <summary>
    /// Held for the writer as a whole, like the omitted-default rule: whatever method writes it,
    /// an operational property is in the stored value and not in the key. A method that wrote one
    /// into the identity would change the key of every declaration using it, and the key is permanent.
    /// </summary>
    [TestMethod]
    public void Every_writer_method_keeps_an_operational_property_out_of_the_key()
    {
        var methods = typeof(SchemaJsonWriter).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .ToList();
        Assert.IsTrue(methods.Count >= 9, "Found almost no writer methods: the check would pass on nothing.");

        var empty = DeclarationCodec.Key(new Written(_ => { }));

        foreach (var method in methods)
        {
            var declaration = new Written(writer =>
            {
                var generic = method.IsGenericMethodDefinition ? method.MakeGenericMethod(typeof(string)) : method;
                var arguments = generic.GetParameters().Select(p => p.Name == "name" ? "p" : Value(p.ParameterType)).ToArray();
                generic.Invoke(writer.Operational, arguments);
            });

            StringAssert.Contains(DeclarationCodec.Value(declaration), "\"p\":", $"SchemaJsonWriter.{method.Name} did not store an operational property.");
            Assert.AreEqual(empty, DeclarationCodec.Key(declaration), $"SchemaJsonWriter.{method.Name} wrote an operational property into the key.");
        }

        // Something in every position, nested ones included: a null or an empty list would be left out anyway.
        static object Value(Type type)
            => type == typeof(string) ? "x"
                : type == typeof(bool) || type == typeof(bool?) ? true
                : type == typeof(int) || type == typeof(int?) ? 1
                : type == typeof(long) || type == typeof(long?) ? 1L
                : type == typeof(IEnumerable<string>) ? new[] { "x" }
                : type == typeof(SqlTemplate) ? SqlTemplate.FromPlaceholders("lower({A})")
                : type == typeof(Action<SchemaJsonWriter>) ? new Action<SchemaJsonWriter>(w => w.String("inner", "x"))
                : type == typeof(Action<SchemaJsonWriter, string>) ? new Action<SchemaJsonWriter, string>((w, item) => w.String("inner", item))
                : throw new NotSupportedException($"No value for a parameter of type {type}: add one, so the new writer method is covered.");
    }
}
