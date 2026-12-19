using Microsoft.EntityFrameworkCore;

namespace Truancy;

public sealed class SemesterDbContext(DbContextOptions<SemesterDbContext> options) : DbContext(options)
{
    public DbSet<SemesterSession> Sessions => Set<SemesterSession>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var session = model.Entity<SemesterSession>();
        session.Property(item => item.Day).IsConcurrencyToken();
        session.HasMany(item => item.Teachers).WithOne().HasForeignKey(item => item.SessionId);
        session.HasMany(item => item.Observations).WithOne().HasForeignKey(item => item.SessionId);
        model.Entity<SessionTeacher>().HasKey(item => new { item.SessionId, item.Subject });
        model.Entity<SessionObservation>().HasKey(item => new { item.SessionId, item.Day, item.Subject });
    }
}

public sealed class SemesterSession
{
    public long Id { get; set; }
    public int Seed { get; init; }
    public int Day { get; set; }
    public int TotalPleasure { get; set; }
    public bool Expelled { get; set; }
    public List<SessionTeacher> Teachers { get; } = [];
    public List<SessionObservation> Observations { get; } = [];
}

public sealed class SessionTeacher
{
    public long SessionId { get; set; }
    public Subject Subject { get; init; }
    public TeacherRule Rule { get; init; }
    public Subject A { get; init; }
    public Subject B { get; init; }
}

public sealed class SessionObservation
{
    public long SessionId { get; set; }
    public int Day { get; init; }
    public Subject Subject { get; init; }
    public bool? Asked { get; init; }
}
