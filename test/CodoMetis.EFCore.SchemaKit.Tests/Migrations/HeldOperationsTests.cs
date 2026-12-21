using System.Collections;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>
/// The one walk from an operation to the operations it holds (#454), held against the operation
/// types themselves: every check that reads an operation's annotations asks it, so a property it
/// does not walk is an operation none of them reads.
/// </summary>
[TestClass]
public sealed class HeldOperationsTests
{
    private const string Mark = "Test:Held";

    private static readonly Assembly[] Assemblies =
    [
        typeof(MigrationOperation).Assembly,
        typeof(SqliteDbContextOptionsBuilder).Assembly,
        typeof(SqlServerDbContextOptionsBuilder).Assembly,
        typeof(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder).Assembly,
    ];

    /// <summary>The type of operation a property holds, by itself or as a list, or null.</summary>
    private static Type? HeldType(Type property)
    {
        if (typeof(MigrationOperation).IsAssignableFrom(property)) return property;

        var element = property.GetInterfaces().Append(property)
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?
            .GetGenericArguments()[0];
        return element is not null && typeof(MigrationOperation).IsAssignableFrom(element) ? element : null;
    }

    /// <summary>Every property of every operation type of the four assemblies that holds an operation.</summary>
    private static IEnumerable<(Type Type, PropertyInfo Property, Type Held)> Holding()
        => from type in Assemblies.SelectMany(assembly => assembly.GetTypes())
           where !type.IsAbstract && typeof(MigrationOperation).IsAssignableFrom(type)
           from property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
           let held = HeldType(property.PropertyType)
           where held is not null
           orderby type.Name, property.Name
           select (type, property, held);

    /// <summary>An operation of the type, or of the first type by name that derives from it, when it is abstract.</summary>
    private static MigrationOperation Make(Type type)
    {
        var made = type.IsAbstract
            ? type.Assembly.GetTypes().Where(t => !t.IsAbstract && type.IsAssignableFrom(t)).OrderBy(t => t.Name, StringComparer.Ordinal).First()
            : type;
        return (MigrationOperation)Activator.CreateInstance(made)!;
    }

    /// <summary>
    /// What was measured on EF Core Relational 11.0.0, Npgsql's, SQL Server's and SQLite's: no
    /// operation type of a provider holds an operation, and the walk names the Relational ones.
    /// A type that gains such a property fails here and in the test below.
    /// </summary>
    [TestMethod]
    public void The_operations_that_hold_operations_are_these()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                "AlterColumnOperation.OldColumn",
                "AlterDatabaseOperation.OldDatabase",
                "AlterSequenceOperation.OldSequence",
                "AlterTableOperation.OldTable",
                "CreateTableOperation.CheckConstraints",
                "CreateTableOperation.Columns",
                "CreateTableOperation.ForeignKeys",
                "CreateTableOperation.PrimaryKey",
                "CreateTableOperation.UniqueConstraints",
            },
            Holding().Select(h => $"{h.Type.Name}.{h.Property.Name}").ToList());
    }

    /// <summary>
    /// Each such property is walked: an operation put there is one the walk hands out, with the
    /// operation that holds it as its container.
    /// </summary>
    [TestMethod]
    public void Every_property_that_holds_an_operation_is_walked()
    {
        List<string> missed = [];
        foreach (var (type, property, held) in Holding())
        {
            var holder = Make(type);
            var inner = Make(held);
            inner.AddAnnotation(Mark, property.Name);

            if (property.PropertyType == held || typeof(MigrationOperation).IsAssignableFrom(property.PropertyType))
            {
                if (property.CanWrite) property.SetValue(holder, inner);
                else ((MigrationOperation)property.GetValue(holder)!).AddAnnotation(Mark, property.Name);
                inner = (MigrationOperation)property.GetValue(holder)!;
            }
            else
            {
                ((IList)property.GetValue(holder)!).Add(inner);
            }

            if (!HeldOperations.Of(holder).Any(h => ReferenceEquals(h.Operation, inner) && ReferenceEquals(h.Container?.Operation, holder)))
                missed.Add($"{type.Name}.{property.Name}");
        }

        Assert.IsEmpty(missed, $"Not walked: {string.Join(", ", missed)}.");
    }

    [TestMethod]
    public void The_operation_comes_first_and_what_it_holds_after_it_with_where_it_stands()
    {
        var table = new CreateTableOperation { Schema = "billing", Name = "Price" };
        var key = new AddForeignKeyOperation { Schema = "billing", Table = "Price", Name = "FK_Price_Tariff" };
        table.ForeignKeys.Add(key);

        var held = HeldOperations.Of(table).ToList();

        Assert.HasCount(2, held);
        Assert.AreSame(table, held[0].Operation);
        Assert.IsNull(held[0].Container);
        Assert.AreSame(key, held[1].Operation);
        Assert.AreEqual(
            "AddForeignKeyOperation 'FK_Price_Tariff' on table 'billing.Price' inside CreateTableOperation on table 'billing.Price'",
            held[1].Describe());
        CollectionAssert.AreEqual(new[] { key }, HeldOperations.Within(table).Select(h => h.Operation).ToList());
    }
}
