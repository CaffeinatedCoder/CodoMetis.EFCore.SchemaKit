using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// A declaration made over an interface and put on an entity type that implements it reads each
/// member by its name. Where the entity type implements the member explicitly, the name is another
/// property of the entity type, or none, and the object would land on another column without an
/// error (#316). This is the check for the paths a declaration keeps as names, its column keys and
/// its included columns; a lambda kept until the model is finalized is the kernel's binding's to
/// check, by the same rule.
/// </summary>
/// <remarks>
/// Which paths a declaration keeps is known for this package's own declarations alone. A
/// declaration of another package made over an interface is refused, since nothing says which
/// members it reads (#424): passed through, its key landed on another column of the member's
/// name.
/// </remarks>
internal static class InterfaceMembers
{
    public static void Require<TEntity>(IPgDeclaration<TEntity> made, IPostgresObject declaration, IReadOnlyEntityType entityType)
        where TEntity : class
    {
        var clrType = entityType.ClrType;

        // What a declaration was made over is said by what it implements, whoever's type it is:
        // the factory's own result and a package's own type are an IPgDeclaration<T> for it alike.
        foreach (var through in MadeOver(made.GetType()))
        {
            if (!through.IsInterface || !through.IsAssignableFrom(clrType)) continue;

            // Asked by the type and not by what Paths returns: no path and a kind nobody here
            // knows the paths of are two answers. A row guard keeps none: what it reads is its
            // condition, a lambda.
            if (declaration is not (PgIndex or PgExclusion or PgRowConstraint))
                throw new InvalidOperationException(PgStrings.MadeOverAnInterfaceByAnotherPackage(
                    declaration.GetType().Name, through.Name, entityType.DisplayName()));

            foreach (var path in Paths(declaration))
            {
                var first = path.Split('.')[0];
                if (Member(through, first) is { } property && !IsPublicPropertyOf(clrType, property))
                    throw new InvalidOperationException(PgStrings.ReadThroughAnotherMember(
                        $"{property.DeclaringType!.Name}.{property.Name}", entityType.DisplayName(), declaration.GetType().Name));
            }
        }
    }

    /// <summary>The entity types a declaration's type says it was made for: one for each <see cref="IPgDeclaration{TEntity}" /> it is.</summary>
    private static IEnumerable<Type> MadeOver(Type made)
        => made.GetInterfaces()
            .Where(implemented => implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(IPgDeclaration<>))
            .Select(implemented => implemented.GetGenericArguments()[0]);

    private static IEnumerable<string> Paths(IPostgresObject declaration)
    {
        IEnumerable<KeyTarget> targets = declaration switch
        {
            PgIndex.BTree index   => index.Keys.Select(key => key.Target),
            PgIndex.Hash index    => [index.Key.Target],
            PgIndex.Gist index    => index.Keys.Select(key => key.Target),
            PgIndex.SpGist index  => [index.Key.Target],
            PgIndex.Gin index     => index.Keys.Select(key => key.Target),
            PgIndex.Brin index    => index.Keys.Select(key => key.Target),
            PgExclusion exclusion => exclusion.ElementList.Select(element => element.Target),
            _                     => [],
        };
        IEnumerable<string> included = declaration switch
        {
            PgIndex.BTree index  => index.Include,
            PgIndex.Gist index   => index.Include,
            PgIndex.SpGist index => index.Include,
            _                    => [],
        };

        return targets.OfType<KeyTarget.Column>().Select(column => column.Path).Concat(included);
    }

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
