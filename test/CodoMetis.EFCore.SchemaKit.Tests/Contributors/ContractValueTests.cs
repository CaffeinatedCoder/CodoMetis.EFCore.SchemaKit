using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Contributors;

/// <summary>The values of the contract: what compares how, and which cases each union has.</summary>
[TestClass]
public sealed class ContractValueTests
{
    [TestMethod]
    public void A_value_list_compares_by_its_elements_in_order()
    {
        ValueList<string> list = ["a", "b"];

        Assert.AreEqual(list, ["a", "b"]);
        Assert.AreEqual(list.GetHashCode(), ((ValueList<string>)["a", "b"]).GetHashCode());
        Assert.AreNotEqual(list, ["b", "a"]);
        Assert.AreNotEqual(list, ["a"]);
        Assert.AreEqual(ValueList<string>.Empty, []);
        Assert.AreEqual("[a, b]", list.ToString());
    }

    [TestMethod]
    public void An_operational_value_is_carried_and_never_compared()
    {
        var on = new Operational<bool>(true);
        var off = new Operational<bool>(false);

        Assert.AreEqual(on, off);
        Assert.AreEqual(on.GetHashCode(), off.GetHashCode());
        Assert.IsTrue(on.Value);
        Assert.IsFalse(off.Value);
    }

    /// <summary>
    /// A public closed union is closed for the major: a case added to one breaks every exhaustive
    /// switch of a contributor that builds with warnings as errors. Adding one here is a decision,
    /// and this is where it is noticed.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(SchemaChange), "InPlace,None,Rebuild")]
    [DataRow(typeof(Impact), "Follows,Lost,RebuildAround,Unaffected")]
    [DataRow(typeof(BaseChange), "BaseObjectChanged,ColumnAltered,ColumnDropped,ColumnRenamed,TableDropped,TableMoved,TableRebuilt,TableRenamed")]
    [DataRow(typeof(Dependency), "Column,OnBaseObject,SchemaObject,WholeTable")]
    [DataRow(typeof(OperationEffect), "Changes,NotWritten,Unknown")]
    [DataRow(typeof(SchemaScope), "Database,Schema,Table")]
    public void A_closed_union_has_the_cases_it_was_decided_with(Type union, string cases)
    {
        var found = union.GetNestedTypes(BindingFlags.Public).Where(union.IsAssignableFrom).Select(t => t.Name).Order(StringComparer.Ordinal);

        Assert.AreEqual(cases, string.Join(",", found));
    }

    /// <summary>
    /// The resolver is two (#444): what needs no table, which a declaration of the model is
    /// handed, and what answers for one table, which a declaration of an entity type is handed.
    /// A member moved from the second to the first would be answered for a model that has no
    /// table; one moved the other way would be missing where the model resolves.
    /// </summary>
    [TestMethod]
    public void The_resolver_without_a_table_has_what_needs_none_and_the_table_resolver_the_rest()
    {
        static string[] Members(Type type) => [.. type
            .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m is PropertyInfo || m is MethodInfo { IsSpecialName: false })
            .Select(m => m.Name)
            .Distinct()
            .Order(StringComparer.Ordinal)];

        CollectionAssert.AreEqual(new[] { "DefaultSchema", "Dialect", "Sql" }, Members(typeof(SchemaResolver)));
        CollectionAssert.AreEqual(new[] { "Collation", "Column", "Name", "StoreType", "Table", "Template" }, Members(typeof(TableResolver)));
        Assert.AreEqual(typeof(SchemaResolver), typeof(TableResolver).BaseType);
    }

    /// <summary>
    /// A contributor is one of two base classes, and the one it derives from says where its
    /// owner's declarations belong: <c>Resolve</c> takes the resolver of that place.
    /// </summary>
    [TestMethod]
    public void Each_base_class_resolves_with_the_resolver_of_its_place()
    {
        static Type ResolvedWith(Type contributor)
            => contributor.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance).Single(m => m.Name == "Resolve" && m.IsAbstract).GetParameters()[1].ParameterType;

        Assert.AreEqual(typeof(TableResolver), ResolvedWith(typeof(SchemaContributor<,>)));
        Assert.AreEqual(typeof(SchemaResolver), ResolvedWith(typeof(ModelSchemaContributor<,>)));
        Assert.IsTrue(typeof(ModelSchemaContributor<,>).GetGenericArguments()[0].GetGenericParameterConstraints().Contains(typeof(IModelSchemaObject)),
            "A declaration of the model says so by its type.");
    }

    /// <summary>
    /// The check of the context's own model as a whole (#400, #411) is one member, abstract on
    /// both base classes, as <c>Plan</c> and <c>ImpactOf</c> are: no default answer, and no
    /// optional hook a contributor compiled against an older contract would lack. It is handed
    /// one value the kernel makes, so a member added to it later breaks no contributor, and it
    /// answers findings.
    /// </summary>
    [TestMethod]
    public void The_check_of_the_model_is_abstract_on_both_base_classes_and_handed_one_value_the_kernel_makes()
    {
        foreach (var contributor in new[] { typeof(SchemaContributor<,>), typeof(ModelSchemaContributor<,>) })
        {
            var check = contributor.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance).Single(m => m.Name == "Check");
            Assert.IsTrue(check.IsAbstract && check.IsFamily, contributor.Name);
            Assert.AreEqual(typeof(IEnumerable<SchemaDiagnostic>), check.ReturnType, contributor.Name);
            Assert.AreEqual(typeof(SchemaCheck<,>), check.GetParameters().Single().ParameterType.GetGenericTypeDefinition(), contributor.Name);
        }

        var asked = typeof(ISchemaContributor).GetMethod(nameof(ISchemaContributor.Check))!;
        Assert.AreEqual(typeof(IReadOnlyList<SchemaDiagnostic>), asked.ReturnType);
        Assert.AreEqual(typeof(SchemaCheck<ISchemaObject, ISchemaDescriptor>), asked.GetParameters().Single().ParameterType);

        static string[] Members(Type type) => [.. type
            .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m is PropertyInfo || m is MethodInfo { IsSpecialName: false })
            .Select(m => m.Name)
            .Order(StringComparer.Ordinal)];

        CollectionAssert.AreEqual(new[] { "Model", "Objects" }, Members(typeof(SchemaCheck<,>)));
        CollectionAssert.AreEqual(new[] { "Declaration", "Description", "Descriptor", "Table", "ToString" }, Members(typeof(CheckedObject<,>)));
        foreach (var type in new[] { typeof(SchemaCheck<,>), typeof(CheckedObject<,>) })
        {
            Assert.IsTrue(type.IsSealed, type.Name);
            Assert.IsEmpty(type.GetConstructors(), $"{type.Name} is made by the kernel alone.");
        }
    }

    /// <summary>
    /// <see cref="NameClaim" /> is one record of a kind, a scope and a name, and no union
    /// (#396; decided with #200 on 2026-12-04, past the plan's "one extensible case each"): its
    /// four cases were all namespaces, PostgreSQL's by name, and kept beside a fifth they would
    /// have been a second way to claim a namespace that never collides with the first.
    /// </summary>
    [TestMethod]
    public void A_name_claim_is_one_record_of_a_kind_a_scope_and_a_name()
    {
        var claim = typeof(NameClaim);

        Assert.IsTrue(claim.IsSealed);
        Assert.AreEqual(0, claim.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Count(claim.IsAssignableFrom), "A case of its own.");
        CollectionAssert.AreEqual(
            new[] { "Kind:NameClaimKind", "Scope:SchemaScope", "Name:Identifier" },
            claim.GetConstructors().Single().GetParameters().Select(p => $"{char.ToUpperInvariant(p.Name![0])}{p.Name[1..]}:{p.ParameterType.Name}").ToList());
        CollectionAssert.AreEquivalent(
            new[] { "Kind", "Scope", "Name" },
            claim.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToList());
    }

    /// <summary>
    /// A kind is the value a package hands out, and no text: two kinds made with the same words
    /// are two kinds, so a claim written with a kind of its own, where the package's was meant,
    /// cannot pass for it by its spelling. Two claims under one kind, in one scope and of one
    /// name are equal.
    /// </summary>
    [TestMethod]
    public void A_kind_of_name_is_the_value_it_was_made_as()
    {
        NameClaimKind one = new("indexes");
        NameClaimKind other = new("indexes");

        Assert.AreNotEqual(one, other);
        Assert.AreEqual("indexes", one.Names);
        Assert.AreEqual("indexes", one.ToString());
        Assert.ThrowsExactly<ArgumentException>(() => new NameClaimKind(" "));
        var (asked, askedAgain) = (DefaultNameKinds.Relation, DefaultNameKinds.Relation);
        Assert.AreSame(asked, askedAgain, "A kind is made once, and handed out.");
        Assert.HasCount(3, new[] { DefaultNameKinds.Relation, DefaultNameKinds.Index, DefaultNameKinds.Constraint }.Distinct());

        Assert.IsNull(typeof(NameClaimKind).GetMethod(nameof(Equals), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly), "A kind compares as the value it is.");
    }

    /// <summary>The three answers a dialect has for two names. A fourth is a decision, as a case of a union is.</summary>
    [TestMethod]
    public void A_dialect_has_three_answers_for_two_names()
        => CollectionAssert.AreEqual(new[] { "OneName", "TwoNames", "NotDecided" }, Enum.GetNames<NameComparison>());

    [TestMethod]
    public void Before_tables_comes_before_every_placement_after_them()
    {
        Assert.IsTrue(SchemaPlacement.BeforeTables.Rank < SchemaPlacement.AfterTables(int.MinValue).Rank);
        Assert.IsTrue(SchemaPlacement.AfterTables(10).Rank < SchemaPlacement.AfterTables(30).Rank);
        Assert.AreEqual(SchemaPlacement.AfterTables(10), SchemaPlacement.AfterTables(10));
        Assert.AreEqual(SchemaPlacement.BeforeTables, SchemaPlacement.BeforeTables);
    }
}
