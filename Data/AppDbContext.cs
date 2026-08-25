using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RestroSync.Models;

namespace RestroSync.Data;

/// <summary>
/// EF Core database context for the RestroSync MySQL (Laragon) database.
/// </summary>
public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<MenuItem>(entity =>
        {
            // Money column — avoid default decimal(18,0) truncation.
            entity.Property(m => m.Price).HasPrecision(18, 2);
        });
    }
}
