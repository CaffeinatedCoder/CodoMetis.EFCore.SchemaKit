using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// One kind of finding as a package ships it: its id, the name a consumer writes in a pattern, its
/// properties in the order its constructor and its deconstruction have them, and the names in
/// <see cref="SchemaDiagnostic.Details" />, each by itself where it holds the property of its own name
/// and as <c>name=Property</c> where it holds another. All of it is permanent once it ships, so each is text here
/// and none is a <c>nameof</c>, which would move with a rename.
/// </summary>
public sealed record FindingKind(string Id, string Name, string Properties, string Details);

/// <summary>Holds a package's kinds of findings to the one table that writes them out.</summary>
public static class FindingTable
{
    public static void Holds(Assembly package, string @namespace, IReadOnlyList<FindingKind> table)
    {
        var kinds = package.GetTypes().Where(type => type.IsSubclassOf(typeof(SchemaDiagnostic)) && !type.IsAbstract).ToList();
        foreach (var kind in kinds)
        {
            Assert.IsTrue(kind.IsPublic, $"{kind} is a finding no consumer can name.");
            Assert.AreEqual(@namespace, kind.Namespace, kind.Name);
        }

        var shipped = kinds.Select(Of).OrderBy(kind => kind.Id, StringComparer.Ordinal).ThenBy(kind => kind.Name, StringComparer.Ordinal);
        Assert.AreEqual(string.Join("\n", table), string.Join("\n", shipped), "An id, a kind's name, its properties and the names of its details are permanent once they ship.");
    }

    private static FindingKind Of(Type kind)
    {
        var properties = kind.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(property => property.Name is not (nameof(SchemaDiagnostic.Message) or nameof(SchemaDiagnostic.Details)))
            .OrderBy(property => property.MetadataToken).Select(property => property.Name).ToArray();

        // Each property is given its own name as its value, so that a detail says which one it holds.
        // One that is a yes or no is given yes, and its detail is told by that.
        var made = kind.GetConstructors().Single(constructor => constructor.GetParameters().Length > 0);
        CollectionAssert.AreEqual(properties, made.GetParameters().Select(parameter => parameter.Name).ToList(), $"{kind.Name}: the constructor's order is the properties'.");
        var finding = (SchemaDiagnostic)made.Invoke([.. made.GetParameters().Select(parameter => parameter.ParameterType == typeof(bool) ? true : (object)parameter.Name!)]);

        Assert.AreEqual(finding.Id, kind.GetField("DiagnosticId")?.GetValue(null), $"{kind.Name}: the constant is the id its findings carry.");
        StringAssert.StartsWith(finding.Message, $"{finding.Id}: ");
        var yes = made.GetParameters().Where(parameter => parameter.ParameterType == typeof(bool)).Select(parameter => parameter.Name!).ToList();
        var details = finding.Details.Select(detail => (detail.Key, Value: detail.Value == "true" ? yes.Single() : detail.Value))
            .Select(detail => detail.Key == char.ToLowerInvariant(detail.Value[0]) + detail.Value[1..] ? detail.Key : $"{detail.Key}={detail.Value}");

        return new(finding.Id, kind.Name, string.Join(" ", properties), string.Join(" ", details));
    }
}
