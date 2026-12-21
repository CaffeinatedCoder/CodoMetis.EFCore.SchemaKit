using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// A lambda is bound to the entity type its declaration is on, and every member it reads is
/// resolved there by its name. A lambda written for another type would read that type's names
/// on this one: a condition written for <c>Journal</c> and put on <c>Ledger</c> was bound to
/// <c>Ledger</c>'s property of the same name, and the index covered rows nobody declared (#452).
/// So the lambda's parameter has to be a type the entity type is: itself, a base type, an
/// interface it implements, or <see cref="object" />.
/// </summary>
/// <remarks>
/// It is asked where the lambda becomes SQL, for every route a declaration takes there, the ones
/// named unchecked included: those leave a path's names unchecked, not whose lambda it is.
/// </remarks>
internal static class LambdaParameters
{
    public static void Require(LambdaExpression lambda, IReadOnlyEntityType entityType)
    {
        if (lambda.Parameters is not [var parameter]) return;

        var clrType = entityType.ClrType;
        if (parameter.Type.IsAssignableFrom(clrType)) return;

        throw new InvalidOperationException(SchemaKitStrings.LambdaForAnotherType(
            lambda.ToString(), parameter.Type.FullName ?? parameter.Type.Name, entityType.DisplayName()));
    }
}
