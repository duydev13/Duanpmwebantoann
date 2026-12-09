using CafeWeb.Models;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Data;

public class CafeDbContext : DbContext
{
    public CafeDbContext(DbContextOptions<CafeDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<PasswordHistory> PasswordHistories => Set<PasswordHistory>();
    public DbSet<CoffeeProduct> Products => Set<CoffeeProduct>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<SecurityAuditLog> SecurityAuditLogs => Set<SecurityAuditLog>();
    public DbSet<BlockedIp> BlockedIps => Set<BlockedIp>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.FullName).HasMaxLength(150).IsRequired();
            entity.Property(u => u.Email).HasMaxLength(200).IsRequired();
            entity.Property(u => u.Password).HasMaxLength(400).IsRequired();
            entity.Property(u => u.Role).HasMaxLength(30).IsRequired();
            entity.Property(u => u.TwoFactorSecret).HasMaxLength(128);
            entity.Property(u => u.BackupCodesHash).HasMaxLength(1000);
            entity.Ignore(u => u.IsLockedOut);
            entity.Ignore(u => u.IsPasswordExpired);
        });

        modelBuilder.Entity<PasswordHistory>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.HasIndex(p => p.UserId);
            entity.Property(p => p.PasswordHash).HasMaxLength(400).IsRequired();
        });

        modelBuilder.Entity<CoffeeProduct>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Name).HasMaxLength(150).IsRequired();
            entity.Property(p => p.Price).HasColumnType("decimal(18,2)");
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.HasKey(o => o.OrderId);
            entity.Property(o => o.UserEmail).HasMaxLength(200);
            entity.Property(o => o.CustomerName).HasMaxLength(150).IsRequired();
            entity.Property(o => o.Phone).HasMaxLength(30).IsRequired();
            entity.Property(o => o.Address).HasMaxLength(300).IsRequired();
            entity.Property(o => o.PaymentMethod).HasMaxLength(50).IsRequired();
            entity.Property(o => o.Status).HasMaxLength(100).IsRequired();
            entity.Ignore(o => o.Total);
            entity.Ignore(o => o.IsVnPay);
            entity.Ignore(o => o.IsSavedToHistory);
            entity.HasMany(o => o.Items)
                .WithOne()
                .HasForeignKey(i => i.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.HasKey(i => i.Id);
            entity.Property(i => i.Name).HasMaxLength(150).IsRequired();
            entity.Property(i => i.Price).HasColumnType("decimal(18,2)");
            entity.Ignore(i => i.Total);
        });

        modelBuilder.Entity<ChatMessage>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.Property(m => m.SenderName).HasMaxLength(120).IsRequired();
            entity.Property(m => m.SenderRole).HasMaxLength(40).IsRequired();
            entity.Property(m => m.Message).HasMaxLength(500).IsRequired();
        });

        modelBuilder.Entity<SecurityAuditLog>(entity =>
        {
            entity.HasKey(l => l.Id);
            entity.HasIndex(l => l.TimestampUtc);
            entity.HasIndex(l => l.EventType);
            entity.Property(l => l.EventType).HasMaxLength(80).IsRequired();
            entity.Property(l => l.Severity).HasMaxLength(20).IsRequired();
            entity.Property(l => l.UserEmail).HasMaxLength(200).IsRequired();
            entity.Property(l => l.UserRole).HasMaxLength(40).IsRequired();
            entity.Property(l => l.IpAddress).HasMaxLength(64).IsRequired();
            entity.Property(l => l.UserAgent).HasMaxLength(300).IsRequired();
            entity.Property(l => l.RequestPath).HasMaxLength(300).IsRequired();
            entity.Property(l => l.HttpMethod).HasMaxLength(16).IsRequired();
            entity.Property(l => l.Details).HasMaxLength(1000).IsRequired();
        });

        modelBuilder.Entity<BlockedIp>(entity =>
        {
            entity.HasKey(b => b.Id);
            entity.HasIndex(b => b.IpAddress).IsUnique();
            entity.Property(b => b.IpAddress).HasMaxLength(64).IsRequired();
            entity.Property(b => b.Reason).HasMaxLength(400).IsRequired();
            entity.Property(b => b.BlockedBy).HasMaxLength(100).IsRequired();
            entity.Ignore(b => b.IsCurrentlyActive);
        });
    }
}
