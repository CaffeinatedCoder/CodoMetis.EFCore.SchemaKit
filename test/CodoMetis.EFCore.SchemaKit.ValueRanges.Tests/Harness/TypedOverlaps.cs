using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.ValueRanges;

namespace CodoMetis.EFCore.SchemaKit.ValueRanges.Tests.Harness;

/// <summary>
/// What a package of ValueRanges' own can offer (CaffeinatedCoder/CodoMetis.ValueRanges#540),
/// written against SchemaKit's public surface with nothing experimental: an <c>Overlaps</c> that
/// takes a range of ValueRanges and nothing else, where the elements start, after an element
/// compared by <c>=</c>, and after any other element. Each is the unchecked operator with the
/// operand's type checked by the compiler.
/// </summary>
/// <remarks>
/// The form that starts the elements, <c>pg.Overlaps(x => x.Period)</c>, is an extension of the
/// factory over its own <c>WithUncheckedOperator</c> (#257). Nothing public makes an
/// <see cref="ExclusionElements{TEntity}" /> but SchemaKit's own methods, and none is needed.
/// The factory has an <c>Overlaps</c> of its own for Npgsql's ranges; the compiler takes this one
/// where that one does not apply. <see cref="SatelliteSurfaceTests" /> holds each form.
/// </remarks>
public static class TypedOverlaps
{
    public static ExclusionElements<TEntity> Overlaps<TEntity>(this PgSchema<TEntity> pg, Expression<Func<TEntity, DateRange>> range)
        where TEntity : class
        => pg.WithUncheckedOperator(range, "&&");

    public static ExclusionElements<TEntity> Overlaps<TEntity>(this PgSchema<TEntity> pg, Expression<Func<TEntity, DateRangeSet>> multirange)
        where TEntity : class
        => pg.WithUncheckedOperator(multirange, "&&");

    public static ExclusionElements<TEntity> Overlaps<TEntity>(this ExclusionDraft<TEntity> draft, Expression<Func<TEntity, DateRange>> range)
        where TEntity : class
        => draft.WithUncheckedOperator(range, "&&");

    public static ExclusionElements<TEntity> Overlaps<TEntity>(this ExclusionElements<TEntity> elements, Expression<Func<TEntity, DateRange>> range)
        where TEntity : class
        => elements.WithUncheckedOperator(range, "&&");

    public static ExclusionElements<TEntity> Overlaps<TEntity>(this ExclusionDraft<TEntity> draft, Expression<Func<TEntity, DateRangeSet>> multirange)
        where TEntity : class
        => draft.WithUncheckedOperator(multirange, "&&");

    /// <summary>
    /// An SP-GiST constraint over a range of ValueRanges (#347). SchemaKit's <c>SpGistExclusion</c>
    /// takes Npgsql's ranges alone; a package builds the same declaration from public parts: the
    /// element the unchecked operator makes, the condition <c>PgSchema.Where</c> makes, and the
    /// record in a <see cref="PgDeclaration{TEntity, TDeclaration}" />. Its lambdas carry no marker
    /// here, so SchemaKit's analyzer does not look at them: a package marks each with an internal
    /// attribute of its own named <c>DeclarationLambdaAttribute</c>, as
    /// <c>[DeclarationLambda("PostgreSQL")]</c> (#426).
    /// </summary>
    public static PgDeclaration<TEntity, PgExclusion.SpGist> SpGistExclusion<TEntity>(
        this PgSchema<TEntity> pg,
        Expression<Func<TEntity, DateRange>> range,
        Expression<Func<TEntity, bool>>? where = null,
        Deferral? deferral = null,
        string? name = null)
        where TEntity : class
        => new(new PgExclusion.SpGist(pg.WithUncheckedOperator(range, "&&").Elements.Single())
        {
            Where = where is null ? null : PgSchema.Where(where).Predicate,
            Deferral = deferral ?? Deferral.NotDeferrable,
            Name = name,
        });
}
