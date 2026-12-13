using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using StudentProjectPapers.Models;

namespace StudentProjectPapers.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<StudentProject> StudentProjects { get; set; }
        public DbSet<StudentDocument> StudentDocuments { get; set; }

        // Academic project repository
        public DbSet<ProjectScreenshot> ProjectScreenshots { get; set; }
        public DbSet<ProjectVersion> ProjectVersions { get; set; }
        public DbSet<ProjectLog> ProjectLogs { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<StudentProject>().HasIndex(p => p.FileHash);
            builder.Entity<ProjectLog>().HasIndex(l => l.ProjectId);
            builder.Entity<ProjectVersion>().HasIndex(v => v.ProjectId);
            builder.Entity<ProjectScreenshot>().HasIndex(s => s.ProjectId);
        }
    }
}