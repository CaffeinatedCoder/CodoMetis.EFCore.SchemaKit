using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// A declaration made over an interface and put on an entity type that implements it reads each
/// member by its name. Where the entity type implements the member explicitly, the name is another
/// property of the entity type, or none, and the object would land on another column without an
/// error (issue 316). The PostgreSQL package has the same check for its own declarations; every
/// path of an index of this package is a name, so this is all of it.
/// </summary>
/// <remarks>
/// Which paths a declaration keeps is known for this package's own index alone. A declaration
/// of another package made over an interface is refused, since nothing says which members it
/// reads (issue 441, and 424 for the PostgreSQL package): passed through, its key landed on
/// another column of the member's name.
/// </remarks>
internal static class InterfaceMembers
{
    public static void Require<TEntity>(ISqlServerDeclaration<TEntity> made, ISqlServerObject declaration, IReadOnlyEntityType entityType)
        where TEntity : class
    {
        var clrType = entityType.ClrType;

        // What a declaration was made over is said by what it implements, whoever's type it is:
        // the factory's own result and a package's own type are an ISqlServerDeclaration<T> for
        // it alike.
        foreach (var through in MadeOver(made.GetType()))
        {
            if (!through.IsInterface || !through.IsAssignableFrom(clrType)) continue;

            // Asked by the type and not by what Paths returns: no path and a kind nobody here
            // knows the paths of are two answers.
            if (declaration is not SqlServerIndex)
                throw new InvalidOperationException(SqlServerStrings.MadeOverAnInterfaceByAnotherPackage(
                    declaration.GetType().Name, through.Name, entityType.DisplayName()));

            foreach (var path in Paths(declaration))
            {
                var first = path.Split('.')[0];
                if (Member(through, first) is { } property && !IsPublicPropertyOf(clrType, property))
                    throw new InvalidOperationException(SqlServerStrings.ReadThroughAnotherMember(
                        $"{property.DeclaringType!.Name}.{property.Name}", entityType.DisplayName(), declaration.GetType().Name));
            }
        }
    }

    /// <summary>The entity types a declaration's type says it was made for: one for each <see cref="ISqlServerDeclaration{TEntity}" /> it is.</summary>
    private static IEnumerable<Type> MadeOver(Type made)
        => made.GetInterfaces()
            .Where(implemented => implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(ISqlServerDeclaration<>))
            .Select(implemented => implemented.GetGenericArguments()[0]);

    private static IEnumerable<string> Paths(ISqlServerObject declaration) => declaration switch
    {
        SqlServerIndex.Nonclustered index => index.Keys.Select(key => key.Path).Concat(index.Include),
        SqlServerIndex index              => index.KeyList.Select(key => key.Path),
        _                                 => [],
    };

    /// <summary>The property of the interface, or of an interface it extends, by its name.</summary>
    private static PropertyInfo? Member(Type @interface, string name)
        => @interface.GetProperty(name)
           ?? @interface.GetInterfaces().Select(inherited => inherited.GetProperty(name)).FirstOrDefault(found => found is not null);

    private static bool IsPublicPropertyOf(Type clrType, PropertyInfo member)
    {
        if (member.GetMethod is not { } getter) return true;

        var map = clrType.GetInterfaceMap(member.DeclaringType!);
        var index = Array.IndexOf(map.InterfaceMethods, getter);
        if (index < 0) return true;

        var target = map.TargetMethods[index];
        return target.IsPublic && !target.DeclaringType!.IsInterface && target.Name == getter.Name;
    }
}
