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
internal static class InterfaceMembers
{
    public static void Require<TEntity>(ISqlServerDeclaration<TEntity> made, ISqlServerObject declaration, IReadOnlyEntityType entityType)
        where TEntity : class
    {
        // Only the factory's own result says which type it was made over; a declaration a package
        // wraps in its own type says nothing more than a record does.
        var type = made.GetType();
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(SqlServerDeclaration<,>)) return;

        var through = type.GetGenericArguments()[0];
        var clrType = entityType.ClrType;
        if (!through.IsInterface || !through.IsAssignableFrom(clrType)) return;

        foreach (var path in Paths(declaration))
        {
            var first = path.Split('.')[0];
            if (Member(through, first) is { } property && !IsPublicPropertyOf(clrType, property))
                throw new InvalidOperationException(SqlServerStrings.ReadThroughAnotherMember(
                    $"{property.DeclaringType!.Name}.{property.Name}", entityType.DisplayName(), declaration.GetType().Name));
        }
    }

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
