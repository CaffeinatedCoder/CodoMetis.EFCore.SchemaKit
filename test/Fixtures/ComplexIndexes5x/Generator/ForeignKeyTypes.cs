using NpgsqlTypes;

namespace Legacy5x;

// The entity types of ForeignKey.cs, in a file of their own: the tests compile this one too.

/// <summary>A room and the period it can be booked in.</summary>
public sealed class Opening
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public NpgsqlRange<DateOnly> Open { get; set; }
}

/// <summary>A stay in a room, which has to lie within its openings.</summary>
public sealed class Visit
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
}
