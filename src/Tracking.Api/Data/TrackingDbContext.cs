using Microsoft.EntityFrameworkCore;
using Shared.Models;

namespace Tracking.Api.Data;

public class TrackingDbContext : DbContext
{
    public TrackingDbContext(DbContextOptions<TrackingDbContext> options) : base(options) { }

    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<ShipmentEvent> ShipmentEvents => Set<ShipmentEvent>();
    public DbSet<TrackingOutboxMessage> TrackingOutboxMessages => Set<TrackingOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shipment>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TrackingCode).IsRequired().HasMaxLength(32);
            entity.HasIndex(e => e.TrackingCode).IsUnique();
            entity.Property(e => e.CurrentStatus).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<ShipmentEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TrackingCode).IsRequired().HasMaxLength(32);
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(e => new { e.ShipmentId, e.Sequence }).IsUnique();

            entity.HasOne<Shipment>()
                .WithMany()
                .HasForeignKey(e => e.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TrackingOutboxMessage>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.TrackingCode).IsRequired().HasMaxLength(32);
            entity.Property(e => e.EventJson).IsRequired();
            entity.HasIndex(e => e.EventId).IsUnique();
            entity.HasIndex(e => new { e.ShipmentId, e.Sequence }).IsUnique();
            entity.HasIndex(e => new { e.PublishedAt, e.Id });
        });
    }
}