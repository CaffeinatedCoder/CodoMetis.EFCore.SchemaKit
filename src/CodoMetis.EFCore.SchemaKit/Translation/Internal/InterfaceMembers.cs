using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// A lambda over an interface reads each member of it by its name, and the name is resolved on
/// the entity type the declaration is put on. Where that type implements the member explicitly,
/// the name is another of its properties, or none, and the object would read another column
/// without an error (#316). So each member the lambda reads through its parameter has to be the
/// entity type's own public property of that name. A lambda over a base class reads the property
/// the entity type inherits, which is that one; it needs no check.
/// </summary>
internal static class InterfaceMembers
{
    public static void Require(LambdaExpression lambda, IReadOnlyEntityType entityType)
    {
        if (lambda.Parameters is not [var parameter]) return;

        var clrType = entityType.ClrType;
        if (!parameter.Type.IsInterface || !parameter.Type.IsAssignableFrom(clrType)) return;

        // Without the marker: Sql.Unchecked(x).Tag reads the member of x, and the marker does not lift this.
        new Reads(parameter, property =>
        {
            if (!IsPublicPropertyOf(clrType, property))
                throw new InvalidOperationException(SchemaKitStrings.ReadThroughAnotherMember(
                    lambda.ToString(), $"{property.DeclaringType!.Name}.{property.Name}", entityType.DisplayName()));
        }).Visit(UncheckedParts.Without(lambda.Body, out _));
    }

    private static bool IsPublicPropertyOf(Type clrType, PropertyInfo member)
    {
        if (member.GetMethod is not { } getter || member.DeclaringType is not { IsInterface: true } declaring
            || !declaring.IsAssignableFrom(clrType))
            return true;

        var map = clrType.GetInterfaceMap(declaring);
        var index = Array.IndexOf(map.InterfaceMethods, getter);
        if (index < 0) return true;

        var target = map.TargetMethods[index];
        return target.IsPublic && !target.DeclaringType!.IsInterface && target.Name == getter.Name;
    }

    /// <summary>Each property read on the parameter itself.</summary>
    private sealed class Reads(ParameterExpression parameter, Action<PropertyInfo> read) : ExpressionVisitor
    {
        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Expression == parameter && node.Member is PropertyInfo property) read(property);
            return base.VisitMember(node);
        }
    }
}
