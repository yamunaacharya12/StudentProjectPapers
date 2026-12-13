using StudentProjectPapers.Data;
using StudentProjectPapers.Models;

namespace StudentProjectPapers.Helpers
{
    public static class ProjectLogHelper
    {
        // Adds a history row. The caller saves the context.
        public static void Add(ApplicationDbContext context, int projectId, string action,
            ApplicationUser? actor, string? details = null, bool visibleToStudent = true)
        {
            context.ProjectLogs.Add(new ProjectLog
            {
                ProjectId = projectId,
                Action = action,
                ActorUserId = actor?.Id,
                ActorName = actor?.FullName,
                Details = details,
                VisibleToStudent = visibleToStudent,
                Timestamp = DateTime.Now
            });
        }
    }
}
