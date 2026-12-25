using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>Every name the statement of an index holds, given to a table with one declared index (#658).</summary>
internal static class LineBreakNames
{
    public const string Nonclustered = "a nonclustered index";
    public const string Clustered = "a clustered index";
    public const string Filtered = "an index with a condition";
    public const string Table = "the table";
    public const string Schema = "the schema";
    public const string Key = "a key's column";
    public const string Carried = "a carried column";

    public static readonly string[] All = [Nonclustered, Clustered, Filtered, Table, Schema, Key, Carried];

    /// <summary>The model with this name in this place. The primary key leaves the table's clustered index to the declared one.</summary>
    public static TicketDb Of(string place, string name, string? connection = null) => Tickets.Declaring(
        ss =>
        [
            place switch
            {
                Nonclustered => ss.Nonclustered(x => x.QueueId, name: name),
                Clustered    => ss.Clustered(x => x.QueueId, name: name),
                Filtered     => ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, name: name),
                Carried      => ss.Nonclustered(x => x.QueueId, include: [x => x.Rank], name: "IX"),
                _            => ss.Nonclustered(x => x.QueueId, name: "IX"),
            },
        ],
        tickets => Configure(tickets, place, name),
        connection);

    private static void Configure(EntityTypeBuilder<Ticket> tickets, string place, string name)
    {
        tickets.HasKey(x => x.Id).IsClustered(false);
        switch (place)
        {
            case Table: tickets.ToTable(name); break;
            case Schema: tickets.ToTable("Tickets", name); break;
            case Key: tickets.Property(x => x.QueueId).HasColumnName(name); break;
            case Carried: tickets.Property(x => x.Rank).HasColumnName(name); break;
        }
    }
}
