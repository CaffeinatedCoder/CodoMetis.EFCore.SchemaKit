using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// The kernel's public surface is what is listed here and nothing else: the registration methods,
/// and the part of the contributor contract that exists, every type of which is marked experimental.
/// The rest of the host is internal on purpose. A type that slipped out in a preview is one a
/// consumer may already depend on.
/// </summary>
[TestClass]
public sealed class PublicSurfaceTests
{
    private static readonly string[] Registration =
    [
        "CodoMetis.EFCore.SchemaKit.SchemaKitDbContextOptionsBuilderExtensions",

        // Not a registration: AcknowledgeLegacyDrop (#479), which a project that moves writes, unmarked.
        "CodoMetis.EFCore.SchemaKit.SchemaKitEntityTypeBuilderExtensions",
        "CodoMetis.EFCore.SchemaKit.SchemaKitServiceCollectionExtensions",
    ];

    /// <summary>
    /// What a consumer calls to ask the database about the model's objects, and what the answer
    /// is read from (#30). Unmarked: a report is read, not implemented, and holds text alone.
    /// The probe behind it is the contract's and is listed there.
    /// </summary>
    private static readonly string[] Verification =
    [
        "CodoMetis.EFCore.SchemaKit.CatalogDifference",
        "CodoMetis.EFCore.SchemaKit.CatalogFinding",
        "CodoMetis.EFCore.SchemaKit.CatalogFinding+Different",
        "CodoMetis.EFCore.SchemaKit.CatalogFinding+Missing",
        "CodoMetis.EFCore.SchemaKit.CatalogFinding+Present",
        "CodoMetis.EFCore.SchemaKit.CatalogFinding+Unverifiable",
        "CodoMetis.EFCore.SchemaKit.SchemaKitDatabaseFacadeExtensions",
        "CodoMetis.EFCore.SchemaKit.SchemaVerificationOptions",
        "CodoMetis.EFCore.SchemaKit.SchemaVerificationReport",
        "CodoMetis.EFCore.SchemaKit.VerifiedObject",
    ];

    /// <summary>
    /// What a consumer reads and amends declarations with. The class is unmarked; the one method
    /// of it that belongs to the contract carries the mark itself.
    /// </summary>
    private static readonly string[] ReadModel =
    [
        "CodoMetis.EFCore.SchemaKit.SchemaDeclarationExtensions",
    ];

    private static readonly string[] ContributorContract =
    [
        "CodoMetis.EFCore.SchemaKit.BaseChange",
        "CodoMetis.EFCore.SchemaKit.BaseChange+BaseObjectChanged",
        "CodoMetis.EFCore.SchemaKit.BaseChange+ColumnAltered",
        "CodoMetis.EFCore.SchemaKit.BaseChange+ColumnDropped",
        "CodoMetis.EFCore.SchemaKit.BaseChange+ColumnRenamed",
        "CodoMetis.EFCore.SchemaKit.BaseChange+TableDropped",
        "CodoMetis.EFCore.SchemaKit.BaseChange+TableMoved",
        "CodoMetis.EFCore.SchemaKit.BaseChange+TableRebuilt",
        "CodoMetis.EFCore.SchemaKit.BaseChange+TableRenamed",
        // What a declared object can need that is neither a table nor SchemaKit's (#383).
        "CodoMetis.EFCore.SchemaKit.BaseObject",
        "CodoMetis.EFCore.SchemaKit.BaseObjectKind",
        "CodoMetis.EFCore.SchemaKit.BaseObjectKinds",
        "CodoMetis.EFCore.SchemaKit.BaseObjectSource",
        "CodoMetis.EFCore.SchemaKit.CatalogProbeContext",
        // What a contributor's check of the context's own model as a whole is handed (#400, #411).
        "CodoMetis.EFCore.SchemaKit.CheckedObject`2",
        "CodoMetis.EFCore.SchemaKit.ColumnAlteration",
        "CodoMetis.EFCore.SchemaKit.ColumnRole",
        "CodoMetis.EFCore.SchemaKit.DefaultNameKinds",
        "CodoMetis.EFCore.SchemaKit.Dependency",
        "CodoMetis.EFCore.SchemaKit.Dependency+Column",
        "CodoMetis.EFCore.SchemaKit.Dependency+OnBaseObject",
        "CodoMetis.EFCore.SchemaKit.Dependency+SchemaObject",
        "CodoMetis.EFCore.SchemaKit.Dependency+WholeTable",
        "CodoMetis.EFCore.SchemaKit.JsonMember",
        "CodoMetis.EFCore.SchemaKit.JsonMemberKind",
        "CodoMetis.EFCore.SchemaKit.OperationEffect",
        "CodoMetis.EFCore.SchemaKit.OperationEffect+Changes",
        "CodoMetis.EFCore.SchemaKit.OperationEffect+NotWritten",
        "CodoMetis.EFCore.SchemaKit.OperationEffect+Unknown",
        "CodoMetis.EFCore.SchemaKit.ICatalogProbe",
        "CodoMetis.EFCore.SchemaKit.IModelSchemaObject",
        // A contributor of objects of the model, resolved without a table (#444).
        "CodoMetis.EFCore.SchemaKit.ModelSchemaContributor`2",
        "CodoMetis.EFCore.SchemaKit.ISchemaContributor",
        "CodoMetis.EFCore.SchemaKit.ISchemaDeclaration`1",
        "CodoMetis.EFCore.SchemaKit.ISchemaDescriptor",
        "CodoMetis.EFCore.SchemaKit.ISchemaDialect",
        "CodoMetis.EFCore.SchemaKit.ISchemaObject",
        "CodoMetis.EFCore.SchemaKit.Identifier",
        "CodoMetis.EFCore.SchemaKit.Impact",
        "CodoMetis.EFCore.SchemaKit.Impact+Follows",
        "CodoMetis.EFCore.SchemaKit.Impact+Lost",
        "CodoMetis.EFCore.SchemaKit.Impact+RebuildAround",
        "CodoMetis.EFCore.SchemaKit.Impact+Unaffected",
        "CodoMetis.EFCore.SchemaKit.NameClaim",
        "CodoMetis.EFCore.SchemaKit.NameClaimKind",
        "CodoMetis.EFCore.SchemaKit.NameComparison",
        "CodoMetis.EFCore.SchemaKit.Operational`1",
        // A name the provider's model takes and the kernel has no word for (#392).
        "CodoMetis.EFCore.SchemaKit.ProviderNameClaim",
        "CodoMetis.EFCore.SchemaKit.QualifiedName",
        "CodoMetis.EFCore.SchemaKit.SchemaChange",
        "CodoMetis.EFCore.SchemaKit.SchemaChange+InPlace",
        "CodoMetis.EFCore.SchemaKit.SchemaChange+None",
        "CodoMetis.EFCore.SchemaKit.SchemaChange+Rebuild",
        "CodoMetis.EFCore.SchemaKit.SchemaCheck`2",
        "CodoMetis.EFCore.SchemaKit.SchemaContributor`2",
        "CodoMetis.EFCore.SchemaKit.SchemaContributorDependencies",
        "CodoMetis.EFCore.SchemaKit.SchemaDeclarationHeader",
        "CodoMetis.EFCore.SchemaKit.SchemaDialect",
        "CodoMetis.EFCore.SchemaKit.SchemaDialectDependencies",
        "CodoMetis.EFCore.SchemaKit.SchemaJsonReader",
        "CodoMetis.EFCore.SchemaKit.SchemaKitPackages",
        "CodoMetis.EFCore.SchemaKit.SchemaJsonWriter",
        "CodoMetis.EFCore.SchemaKit.SchemaPlacement",
        "CodoMetis.EFCore.SchemaKit.SchemaResolver",
        "CodoMetis.EFCore.SchemaKit.LegacyDeclarationReader`1",
        "CodoMetis.EFCore.SchemaKit.LegacyPropertyDeclarationReader`1",
        "CodoMetis.EFCore.SchemaKit.LegacyOperationRewriter",
        "CodoMetis.EFCore.SchemaKit.SchemaModelObject",
        "CodoMetis.EFCore.SchemaKit.SchemaScope",
        "CodoMetis.EFCore.SchemaKit.SchemaScope+Database",
        "CodoMetis.EFCore.SchemaKit.SchemaScope+Schema",
        "CodoMetis.EFCore.SchemaKit.SchemaScope+Table",
        "CodoMetis.EFCore.SchemaKit.SchemaSql",
        "CodoMetis.EFCore.SchemaKit.SqlFragment",
        "CodoMetis.EFCore.SchemaKit.SqlHandler",
        "CodoMetis.EFCore.SchemaKit.SqlName",
        "CodoMetis.EFCore.SchemaKit.SqlOperator",
        "CodoMetis.EFCore.SchemaKit.SqlSegment",
        "CodoMetis.EFCore.SchemaKit.SqlSegment+Column",
        "CodoMetis.EFCore.SchemaKit.SqlSegment+Raw",
        "CodoMetis.EFCore.SchemaKit.SqlSegment+Text",
        "CodoMetis.EFCore.SchemaKit.SpelledArgument",
        "CodoMetis.EFCore.SchemaKit.SpelledCall",
        "CodoMetis.EFCore.SchemaKit.SpelledOperand",
        "CodoMetis.EFCore.SchemaKit.SqlSpelling",
        "CodoMetis.EFCore.SchemaKit.TableRef",
        // What a contributor of a table's objects is handed, beside the resolver without a table (#444).
        "CodoMetis.EFCore.SchemaKit.TableResolver",
    ];

    /// <summary>
    /// What a declaration is made of: a consumer writes these and reads them back, so they carry no
    /// experimental mark. A type added here is one a consumer depends on from the first preview.
    /// </summary>
    private static readonly string[] DeclarationValues =
    [
        "CodoMetis.EFCore.SchemaKit.KeyTarget",
        "CodoMetis.EFCore.SchemaKit.KeyTarget+Column",
        "CodoMetis.EFCore.SchemaKit.KeyTarget+Template",
        "CodoMetis.EFCore.SchemaKit.Predicate",
        // The marker a consumer writes into a lambda for SQL of their own (#220).
        "CodoMetis.EFCore.SchemaKit.Sql",
        "CodoMetis.EFCore.SchemaKit.SqlTemplate",
        "CodoMetis.EFCore.SchemaKit.ValueList",
        "CodoMetis.EFCore.SchemaKit.ValueList`1",
    ];

    /// <summary>
    /// What a consumer catches and reads when a model is refused for what it declares. Unmarked for
    /// the same reason: nobody implements these.
    /// </summary>
    private static readonly string[] Diagnostics =
    [
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+BelongsToBaseType",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+DeclaredTwice",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+JsonMemberTypeNotKept",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+LegacyAnnotation",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+MissingDependency",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+NameTooLong",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+NameCollision",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+NoCreationOrder",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+NoSingleTable",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+OneNameForTwoObjects",
        "CodoMetis.EFCore.SchemaKit.SchemaDiagnostic+PossibleNameCollision",
        "CodoMetis.EFCore.SchemaKit.SchemaValidationException",
    ];

    private static Type[] Exported => typeof(SchemaKitDbContextOptionsBuilderExtensions).Assembly.GetExportedTypes();

    [TestMethod]
    public void The_public_types_are_the_ones_meant_to_be()
        => CollectionAssert.AreEqual(
            Registration.Concat(Verification).Concat(ReadModel).Concat(ContributorContract).Concat(DeclarationValues).Concat(Diagnostics).Order(StringComparer.Ordinal).ToList(),
            Exported.Select(t => t.FullName).Order(StringComparer.Ordinal).ToList(),
            "The public surface changed: " + string.Join(", ", Exported.Select(t => t.FullName)));

    /// <summary>
    /// A lambda becomes one provider's SQL, so whatever in the kernel takes one is handed that
    /// provider's spelling and is the contract's, not a consumer's (#132). A public method that
    /// took a lambda and no spelling would spell it as some provider's for every caller, which is
    /// how PostgreSQL's text would reach a declaration for another database.
    /// </summary>
    [TestMethod]
    public void Whatever_takes_a_lambda_takes_the_providers_spelling_and_is_marked()
    {
        var takingALambda = Exported
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetParameters().Any(p => typeof(System.Linq.Expressions.LambdaExpression).IsAssignableFrom(p.ParameterType)))
            .ToList();

        CollectionAssert.AreEquivalent(new[] { "KeyTarget.Of", "Predicate.Of" }, takingALambda.Select(m => $"{m.DeclaringType!.Name}.{m.Name}").ToList());

        foreach (var method in takingALambda)
        {
            Assert.IsTrue(method.GetParameters().Any(p => p.ParameterType == typeof(SqlSpelling)), $"{method.DeclaringType!.Name}.{method.Name} takes no spelling");
            Assert.AreEqual("SK9001", method.GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>()?.DiagnosticId, $"{method.DeclaringType!.Name}.{method.Name} is not marked");
        }
    }

    /// <summary>
    /// The kernel has no spelling of its own (#184): a spelling is a provider's package's, derived
    /// from the abstract class. One held here would be some provider's SQL in the kernel, and the
    /// value a package for another database passes for want of its own.
    /// </summary>
    [TestMethod]
    public void The_kernel_holds_no_spelling_and_its_surface_names_no_provider()
    {
        var kernel = typeof(SqlSpelling).Assembly;

        Assert.IsTrue(typeof(SqlSpelling).IsAbstract);
        CollectionAssert.AreEqual(
            Array.Empty<string>(),
            kernel.GetTypes().Where(t => t != typeof(SqlSpelling) && typeof(SqlSpelling).IsAssignableFrom(t)).Select(t => t.FullName).ToList(),
            "A spelling in the kernel.");
        CollectionAssert.AreEqual(
            Array.Empty<string>(),
            typeof(SqlSpelling).GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(m => m.Name).ToList(),
            "A static member of SqlSpelling is a spelling the kernel hands out.");

        string[] providers = ["Postgre", "Npgsql", "SqlServer", "Sqlite", "MySql", "Oracle"];
        var names = Exported.Select(t => t.FullName!)
            .Concat(Exported.SelectMany(t => t.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                                              .Select(m => $"{t.FullName}.{m.Name}")));

        CollectionAssert.AreEqual(
            Array.Empty<string>(),
            names.Where(name => providers.Any(provider => name.Contains(provider, StringComparison.OrdinalIgnoreCase))).ToList(),
            "A public name of the kernel names a provider.");
    }

    /// <summary>
    /// What a package answers for a rewriter of an earlier package's operations (#311): every
    /// annotation it replays, and the operations for one that carries them. Both abstract, since
    /// the contract has no optional hook: a rewriter that left its annotations to a default would
    /// name one and be handed operations with two. There is no member for one annotation beside
    /// the list: two members could disagree.
    /// </summary>
    [TestMethod]
    public void A_legacy_operation_rewriter_answers_every_annotation_it_replays_and_the_operations_for_them()
    {
        var members = typeof(LegacyOperationRewriter)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly)
            .ToList();

        CollectionAssert.AreEqual(
            new[] { "IReadOnlyList<MigrationOperation> Rewrite", "IReadOnlyList<String> get_Annotations" },
            members.Select(m => $"{m.ReturnType.Name[..^2]}<{m.ReturnType.GenericTypeArguments.Single().Name}> {m.Name}").Order(StringComparer.Ordinal).ToList());
        Assert.IsTrue(members.All(m => m.IsAbstract), "Every member of a rewriter is the package's to answer.");
        Assert.IsTrue(typeof(LegacyOperationRewriter).GetMethod("get_Annotations")!.IsPublic);
        Assert.IsTrue(typeof(LegacyOperationRewriter).GetMethod("Rewrite", BindingFlags.NonPublic | BindingFlags.Instance)!.IsFamily);
    }

    /// <summary>
    /// Until rc.1 the contract may change, so using it takes a deliberate opt-in: every public type
    /// outside the registration and the declaration values carries the experimental diagnostic,
    /// top-level or nested under one that does.
    /// </summary>
    [TestMethod]
    public void Every_contract_type_is_marked_experimental()
    {
        var unmarked = Exported
            .Where(t => !Registration.Contains(t.FullName) && !Verification.Contains(t.FullName) && !ReadModel.Contains(t.FullName) && !DeclarationValues.Contains(t.FullName) && !Diagnostics.Contains(t.FullName))
            .Where(t => (t.DeclaringType ?? t).GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>()?.DiagnosticId != "SK9001")
            .Select(t => t.FullName)
            .ToList();

        Assert.AreEqual(0, unmarked.Count, "Public without [Experimental(\"SK9001\")]: " + string.Join(", ", unmarked));
    }

    /// <summary>
    /// Reading and amending carry no mark; <c>Declare</c>, which only a contributor's package
    /// calls, does, on an entity type and on the model alike (#443). A method added to the class
    /// has to be put on one side here.
    /// </summary>
    [TestMethod]
    public void Of_the_declaration_methods_only_Declare_is_marked_experimental()
    {
        var marked = typeof(SchemaDeclarationExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .ToDictionary(
                m => $"{m.Name}({m.GetParameters()[0].ParameterType.Name})",
                m => m.GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>()?.DiagnosticId);

        Assert.IsNull(typeof(SchemaDeclarationExtensions).GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>());
        CollectionAssert.AreEquivalent(
            new Dictionary<string, string?>
            {
                ["Declare(IMutableEntityType)"] = "SK9001",
                ["Redeclare(IMutableEntityType)"] = null,
                ["GetDeclarations(IReadOnlyEntityType)"] = null,
                ["FindDeclaration(IReadOnlyEntityType)"] = null,
                ["Declare(IMutableModel)"] = "SK9001",
                ["Redeclare(IMutableModel)"] = null,
                ["GetDeclarations(IReadOnlyModel)"] = null,
                ["FindDeclaration(IReadOnlyModel)"] = null,
            },
            marked);
    }

    /// <summary>The other way round: a consumer who writes a declaration is asked for no opt-in.</summary>
    [TestMethod]
    public void No_declaration_value_and_no_diagnostic_is_marked_experimental()
    {
        var marked = Exported
            .Where(t => DeclarationValues.Contains(t.FullName) || Diagnostics.Contains(t.FullName) || Verification.Contains(t.FullName))
            .Where(t => (t.DeclaringType ?? t).GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>() is not null)
            .Select(t => t.FullName)
            .ToList();

        Assert.AreEqual(0, marked.Count, "Marked experimental: " + string.Join(", ", marked));
    }

    /// <summary>
    /// A report is what a consumer reads with nothing suppressed, so none of its members is
    /// marked and none takes or returns a type of the marked contract: the compiler reports a
    /// marked type where it is written, and a consumer writes the type of what they read.
    /// </summary>
    [TestMethod]
    public void What_a_consumer_reads_from_the_verifier_shows_nothing_of_the_contract()
    {
        static bool Marked(Type type)
            => type.GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>() is not null
               || (type.DeclaringType is { } outer && Marked(outer))
               || (type.HasElementType && Marked(type.GetElementType()!))
               || (type.IsGenericType && type.GetGenericArguments().Any(Marked));

        var offenders = Exported
            .Where(t => Verification.Contains(t.FullName))
            .SelectMany(t => t.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(member => member.GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>() is not null || member switch
            {
                MethodInfo method     => Marked(method.ReturnType) || method.GetParameters().Any(p => Marked(p.ParameterType)),
                PropertyInfo property => Marked(property.PropertyType),
                ConstructorInfo ctor  => ctor.IsPublic && ctor.GetParameters().Any(p => Marked(p.ParameterType)),
                _                     => false,
            })
            .Select(member => $"{member.DeclaringType!.Name}.{member.Name}")
            .ToList();

        CollectionAssert.AreEqual(Array.Empty<string>(), offenders, "Marked, or showing a marked type: " + string.Join(", ", offenders));
        CollectionAssert.AreEqual(
            new[] { "VerifySchemaKitAsync", "VerifySchemaKitAsync" },
            typeof(SchemaKitDatabaseFacadeExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(m => m.Name).ToList());
    }

    [TestMethod]
    public void The_registration_methods_are_the_ones_meant_to_be()
    {
        var methods = Exported
            .Where(t => Registration.Contains(t.FullName))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Select(m => m.Name).Order().ToList();

        CollectionAssert.AreEqual(new[] { "AcknowledgeLegacyDrop", "AddEntityFrameworkSchemaKit", "AddLegacyDeclarationReader", "AddLegacyOperationRewriter", "AddSchemaContributor", "UseSchemaKit", "UseSchemaKit" }, methods);
    }

    /// <summary>The registration methods that belong to the contract carry its mark, on a type that does not.</summary>
    [TestMethod]
    [DataRow(nameof(SchemaKitServiceCollectionExtensions.AddSchemaContributor))]
    [DataRow(nameof(SchemaKitServiceCollectionExtensions.AddLegacyDeclarationReader))]
    [DataRow(nameof(SchemaKitServiceCollectionExtensions.AddLegacyOperationRewriter))]
    public void The_registrations_of_the_contract_are_marked_experimental(string method)
        => Assert.AreEqual(
            "SK9001",
            typeof(SchemaKitServiceCollectionExtensions).GetMethod(method)!
                .GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>()?.DiagnosticId);

    /// <summary>
    /// The only resolver is the kernel's: one of someone else's could answer the two sides of a diff
    /// differently. And a statement builder, a writer or a reader is handed out, never made.
    /// </summary>
    [TestMethod]
    public void What_the_kernel_hands_out_cannot_be_made_outside_it()
    {
        var offenders = new[] { typeof(SchemaResolver), typeof(TableResolver), typeof(SchemaSql), typeof(SchemaJsonWriter), typeof(SchemaJsonReader) }
            .Where(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Any(c => c.IsPublic || c.IsFamily || c.IsFamilyOrAssembly))
            .Select(t => t.Name)
            .ToList();

        Assert.AreEqual(0, offenders.Count, "Constructible outside the kernel: " + string.Join(", ", offenders));
    }

    /// <summary>No value a statement is built from can be made from text by a caller.</summary>
    [TestMethod]
    public void No_value_type_of_the_vocabulary_has_a_public_constructor_taking_a_string()
    {
        var offenders = new[] { typeof(Identifier), typeof(SqlName), typeof(SqlOperator), typeof(SqlFragment), typeof(SchemaSql) }
            .Where(t => t.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(string) || p.ParameterType == typeof(object)))
                        || t.GetMethods(BindingFlags.Public | BindingFlags.Static).Any(m => m.Name is "op_Implicit" or "op_Explicit"))
            .Select(t => t.Name)
            .ToList();

        Assert.AreEqual(0, offenders.Count, "Constructible or convertible from text: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// A name the database defines says how it is written, and a bare one has nothing between
    /// it and the statement (#397). What makes one is listed: the dialect's two members, and the
    /// two ways a class derived from the kernel's dialect has, which no other code can call.
    /// And what a name says of itself has no setter, so no <c>with</c> changes it.
    /// </summary>
    [TestMethod]
    public void A_name_the_database_defines_is_made_by_a_dialect_alone()
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var makers = Exported
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => method.ReturnType == typeof(SqlName) && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly))
            .Where(method => method.DeclaringType != typeof(SqlName) && !method.IsSpecialName)
            .Select(method => $"{(method.IsPublic ? "public" : "protected")} {method.DeclaringType!.Name}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})")
            .Order(StringComparer.Ordinal)
            .ToList();

        CollectionAssert.AreEqual(
            new[]
            {
                "protected SchemaDialect.BareName(String)",
                "protected SchemaDialect.DelimitedName(String)",
                "protected SchemaDialect.WithFinding(SqlName, SchemaDiagnostic)",
                "public ISchemaDialect.Collation(String)",
                "public ISchemaDialect.Name(String)",
                "public SchemaDialect.Collation(String)",
                "public SchemaDialect.Name(String)",
            },
            makers,
            string.Join("\n", makers));

        CollectionAssert.AreEqual(
            new[] { "Finding", "IsBare", "Name" },
            typeof(SqlName).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.Name != "EqualityContract").Select(p => p.Name).Order().ToList());
        Assert.AreEqual(
            "",
            string.Join(", ", typeof(SqlName).GetProperties(declared).Where(p => p.SetMethod is not null).Select(p => p.Name)),
            "A property of a name can be set, by an initializer or by 'with'.");
        Assert.AreEqual(0, typeof(SqlName).GetFields(BindingFlags.Public | BindingFlags.Instance).Length);
    }

    /// <summary>
    /// Text becomes a fragment through the dialect alone, which escapes or checks it: a literal,
    /// a store type. A statement becomes a constant from a fragment, never from text (#156):
    /// <c>SchemaSql.StatementConstant</c> takes what was composed through the holes, and the
    /// dialect's member it asks hands back text, which no hole takes. Every public way from a
    /// string to a fragment is listed here, so one added later is a decision and not a
    /// convenience.
    /// </summary>
    [TestMethod]
    public void A_fragment_is_made_from_text_by_the_dialect_alone()
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var fromText = Exported
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => method.ReturnType == typeof(SqlFragment) && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly))
            .Where(method => method.GetParameters().Any(p => p.ParameterType == typeof(string)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})")
            .Order(StringComparer.Ordinal)
            .ToList();

        CollectionAssert.AreEqual(
            new[]
            {
                "ISchemaDialect.Literal(String)",
                "ISchemaDialect.Literal(String, Boolean)",
                "ISchemaDialect.TypeName(String)",
                "SchemaDialect.Literal(String)",
                "SchemaDialect.Literal(String, Boolean)",
                "SchemaDialect.TypeName(String)",
                "SchemaSql.Literal(String)",
                "TableResolver.Column(String)",
            },
            fromText,
            string.Join("\n", fromText));

        var constant = typeof(SchemaSql).GetMethod(nameof(SchemaSql.StatementConstant))!;
        Assert.AreEqual(typeof(SqlFragment), constant.GetParameters().Single().ParameterType);
        Assert.AreEqual(typeof(string), typeof(ISchemaDialect).GetMethod(nameof(ISchemaDialect.StatementConstant))!.ReturnType);
    }

    /// <summary>The handler has an overload per safe kind and none that would take a string, an object or a format.</summary>
    [TestMethod]
    public void The_handler_has_no_hole_for_text()
    {
        var holes = typeof(SqlHandler).GetMethods().Where(m => m.Name == "AppendFormatted").ToList();
        var types = holes.Select(m => m.GetParameters().Single().ParameterType).ToList();

        CollectionAssert.AreEquivalent(
            new[] { typeof(Identifier), typeof(TableRef), typeof(QualifiedName), typeof(SqlName), typeof(SqlOperator), typeof(SqlFragment), typeof(int), typeof(long) },
            types);
        Assert.IsFalse(holes.Any(m => m.IsGenericMethod), "A generic AppendFormatted<T> would accept a string.");
    }

    /// <summary>
    /// The literal parts are the compiler's constants. The handler is public, so AppendLiteral can be
    /// called by hand; its one overload expects a constant, which a contributor's build checks (#109,
    /// KernelProbeTests E11).
    /// </summary>
    [TestMethod]
    public void The_handler_takes_a_constant_for_a_literal()
    {
        var literal = typeof(SqlHandler).GetMethods().Where(m => m.Name == "AppendLiteral").ToList();

        Assert.HasCount(1, literal);
        var parameter = literal[0].GetParameters().Single();
        Assert.AreEqual(typeof(string), parameter.ParameterType);
        Assert.IsTrue(parameter.IsDefined(typeof(System.Diagnostics.CodeAnalysis.ConstantExpectedAttribute)), "AppendLiteral takes any string without [ConstantExpected].");
    }
}
