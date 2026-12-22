using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

internal static partial class ParityModel
{
    /// <summary>
    /// With SchemaKit wired as a consumer of the PostgreSQL package wires it, which is what gives
    /// the context a resolver, and the dialect that writes a member of a JSON document.
    /// </summary>
    public static DbContextOptions<ParityQueryContext> Options(string connection)
        => new DbContextOptionsBuilder<ParityQueryContext>()
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection, o => CodoMetis.EFCore.SchemaKit.PostgreSQL.SchemaKitNpgsqlDbContextOptionsBuilderExtensions.UseSchemaKit(o))
            .Options;
}
