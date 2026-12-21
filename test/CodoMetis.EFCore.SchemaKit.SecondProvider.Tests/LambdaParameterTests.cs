using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>Something that can be switched on: an interface <see cref="Lamp" /> implements.</summary>
public interface ISwitchable
{
    bool Active { get; }
}

/// <summary>The base type of <see cref="Lamp" />, which is no entity type of the models here.</summary>
public abstract class Fixture
{
    public bool Active { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>The entity type the declarations are on.</summary>
public sealed class Lamp : Fixture, ISwitchable;

/// <summary>Another type with the same names, which no model here maps.</summary>
public sealed class Banner
{
    public bool Active { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// Issue 452: the kernel binds a lambda on the entity type its declaration is on, and resolves
/// every member it reads there by its name. A lambda written for another type is refused when
/// the model is built, with the lambda and both types named; one over the entity type, a base
/// type, an interface it implements or <see cref="object" /> is bound as before. The rule is the
/// kernel's, so it is held here on SQL Server and SQLite, through contributors written against
/// the public contract alone, for a condition and for a key that is an expression.
/// </summary>
[TestClass]
public sealed class LambdaParameterTests
{
    private static void RequireRefused(Action bind, string lambda)
    {
        var message = Assert.ThrowsExactly<InvalidOperationException>(bind).Message;
        StringAssert.Contains(message, $"The lambda '{lambda}' is written for {typeof(Banner).FullName}, and its declaration is on Lamp, which is no {typeof(Banner).FullName}");
        StringAssert.Contains(message, "Write the lambda over Lamp, a type it derives from, an interface it implements, or object.");
    }

    [TestMethod]
    public void A_condition_written_for_another_type_is_refused_on_SQL_Server()
        => RequireRefused(() => Bound.WhereOn<Lamp, Banner>(b => b.Active), "b => b.Active");

    [TestMethod]
    public void A_key_written_for_another_type_is_refused_on_SQLite()
        => RequireRefused(() => Bound.KeyOn<Lamp, Banner, string>(b => b.Name.Trim()), "b => b.Name.Trim()");

    [TestMethod]
    public void A_condition_over_what_the_entity_type_is_is_bound_as_over_the_entity_type()
    {
        var itself = Bound.Where<Lamp>(x => x.Active);
        Assert.AreEqual("{Active} = CAST(1 AS bit)", itself);

        Assert.AreEqual(itself, Bound.WhereOn<Lamp, Fixture>(x => x.Active));
        Assert.AreEqual(itself, Bound.WhereOn<Lamp, ISwitchable>(x => x.Active));
        Assert.AreEqual(Bound.Where<Lamp>(x => Sql.Raw<bool>("{Active} = 1")), Bound.WhereOn<Lamp, object>(x => Sql.Raw<bool>("{Active} = 1")));
    }

    [TestMethod]
    public void A_key_over_what_the_entity_type_is_is_bound_as_over_the_entity_type()
    {
        var itself = Bound.Key((Lamp x) => x.Name.Trim());
        Assert.AreEqual(new KeyTarget.Template(SqlTemplate.FromPlaceholders("trim({Name})")), itself);

        Assert.AreEqual(itself, Bound.KeyOn<Lamp, Fixture, string>(x => x.Name.Trim()));
        Assert.AreEqual(Bound.Key((Lamp x) => Sql.Raw<string>("trim({Name})")), Bound.KeyOn<Lamp, object, string>(x => Sql.Raw<string>("trim({Name})")));
    }
}
