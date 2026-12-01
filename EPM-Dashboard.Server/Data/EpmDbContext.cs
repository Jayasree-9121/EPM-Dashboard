using Microsoft.EntityFrameworkCore;

namespace EPM_Dashboard.Server.Data;

public class EpmDbContext(DbContextOptions<EpmDbContext> options) : DbContext(options)
{
    public DbSet<JobRecord> Jobs => Set<JobRecord>();

    public DbSet<EnvironmentRow> Environments => Set<EnvironmentRow>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Existing table owned by the Oracle-EPM database; mapped as a view so we never create or alter it.
        b.Entity<EnvironmentRow>(e =>
        {
            e.HasNoKey().ToView("Environment");
            e.Property(x => x.Id).HasColumnName("ID");
            e.Property(x => x.Name).HasColumnName("Name");
            e.Property(x => x.EnvUrl).HasColumnName("Env_URL");
        });

        b.Entity<JobRecord>(e =>
        {
            e.ToTable("Job");
            e.HasKey(x => x.Id);

            e.Property(x => x.Environment).HasMaxLength(100).IsRequired();
            e.Property(x => x.Application).HasMaxLength(200).IsRequired();
            e.Property(x => x.JobId).HasMaxLength(100).IsRequired();
            e.Property(x => x.JobName).HasMaxLength(400).IsRequired();
            e.Property(x => x.JobType).HasMaxLength(100).IsRequired();
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RawStatusText).HasMaxLength(200);
            // Details stays nvarchar(max): Oracle error text can be long.

            e.HasIndex(x => new { x.Environment, x.Application, x.JobId }).IsUnique();
            e.HasIndex(x => x.StartTime);
            e.HasIndex(x => x.Status);
        });
    }
}
