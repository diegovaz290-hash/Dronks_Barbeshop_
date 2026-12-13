using Microsoft.EntityFrameworkCore;
namespace Dronks.Api;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AdminUser> Admins => Set<AdminUser>();
    public DbSet<BarberService> Services => Set<BarberService>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<Barber> Barbers => Set<Barber>();
    public DbSet<ShopSettings> ShopSettings => Set<ShopSettings>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AdminUser>().HasIndex(x => x.Email).IsUnique();
        b.Entity<Barber>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<BarberService>().Property(x => x.Price).HasPrecision(10, 2);
        b.Entity<Booking>().HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId);
        b.Entity<Booking>().HasIndex(x => new { x.Date, x.Time }).IsUnique().HasFilter("\"Status\" <> 'Cancelado'");
        b.Entity<ShopSettings>().Property(x => x.Id).ValueGeneratedNever();
        b.Entity<ShopSettings>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<ShopSettings>().Property(x => x.Tagline).HasMaxLength(200);
    }
}

public class AdminUser { public int Id { get; set; } public string Email { get; set; } = ""; public string PasswordHash { get; set; } = ""; }
public class BarberService { public int Id { get; set; } public string Name { get; set; } = ""; public string Description { get; set; } = ""; public decimal Price { get; set; } public int DurationMinutes { get; set; } = 30; public bool Active { get; set; } = true; }
public class Barber { public int Id { get; set; } public string Name { get; set; } = ""; public string Bio { get; set; } = ""; public string PhotoUrl { get; set; } = ""; public bool Active { get; set; } = true; }
public class Booking { public int? BarberId { get; set; } public Barber? Barber { get; set; } public int Id { get; set; } public string ClientName { get; set; } = ""; public string Phone { get; set; } = ""; public int ServiceId { get; set; } public BarberService? Service { get; set; } public DateTime Date { get; set; } public TimeOnly Time { get; set; } public string PaymentMethod { get; set; } = "Pix no local"; public string Status { get; set; } = "Pendente"; public DateTime CreatedAt { get; set; } = DateTime.UtcNow; }

// Registro único (Id = 1) com nome e logotipo da barbearia.
public class ShopSettings { public int Id { get; set; } = 1; public string Name { get; set; } = "Dronks Barbeshop"; public string Tagline { get; set; } = ""; public string LogoUrl { get; set; } = ""; }

public record LoginRequest(string Email, string Password);
public record BookingRequest(string ClientName, string Phone, int ServiceId, int? BarberId, DateTime Date, TimeOnly Time, string? PaymentMethod);
public record StatusRequest(string Status);
public record ServiceRequest(string Name, string Description, decimal Price, int DurationMinutes, bool? Active = null);
public record BarberRequest(string Name, string Bio, bool Active);
public record ShopRequest(string Name, string? Tagline);
