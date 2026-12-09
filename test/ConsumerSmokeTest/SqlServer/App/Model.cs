using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;

namespace Shop;

public sealed class Booking
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public DateTime Start { get; set; }
    public DateTime? CancelledOn { get; set; }
    public string Guest { get; set; } = "";
}

public sealed class Room
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public int Floor { get; set; }
}

/// <summary>
/// One constructor, taking the options: what <c>AddDbContextPool</c> requires, and what
/// <c>dotnet ef</c> reaches through the host Program.cs builds.
/// </summary>
public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<Room> Rooms => Set<Room>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Booking>(booking =>
        {
            booking.ToTable("bookings");
            booking.Property(x => x.Guest).HasMaxLength(100);

            // A room is booked once for a start, among the bookings not cancelled: a unique index with
            // a condition. SMOKE_MODEL=changed drops the condition, a change only SchemaKit's differ
            // can see.
            var changed = Environment.GetEnvironmentVariable("SMOKE_MODEL") == "changed";

            booking.DeclareSqlServer(ss =>
            [
                changed
                    ? ss.Nonclustered([ss.Key(x => x.RoomId), ss.Key(x => x.Start)], unique: true, name: "ux_bookings_room_start")
                    : ss.Nonclustered([ss.Key(x => x.RoomId), ss.Key(x => x.Start)], unique: true, where: x => x.CancelledOn == null, name: "ux_bookings_room_start"),

                // The cancelled bookings of a room, the latest first, with the guest carried along.
                ss.Nonclustered(
                    [ss.Key(x => x.RoomId), ss.Key(x => x.CancelledOn).Desc()],
                    where: x => x.CancelledOn != null,
                    include: [x => x.Guest],
                    name: "ix_bookings_cancelled"),
            ]);
        });

        modelBuilder.Entity<Room>(room =>
        {
            room.ToTable("rooms");
            room.HasKey(x => x.Id).IsClustered(false);
            room.Property(x => x.Number).HasMaxLength(20);

            // The table's rows by floor, compressed, and a room's number taken once.
            room.DeclareSqlServer(ss =>
            [
                ss.Clustered([ss.Key(x => x.Floor), ss.Key(x => x.Number)], compression: Compression.Page, name: "cx_rooms_floor"),
                ss.Nonclustered(x => x.Number, unique: true, fillFactor: 80, name: "ux_rooms_number"),
            ]);
        });
    }
}
