using StudentProjectPapers.Models;

namespace StudentProjectPapers.Helpers
{
    public static class ProjectQueryExtensions
    {
        // Only approved projects may appear in repository lists, dashboards and downloads.
        public static IQueryable<StudentProject> Approved(this IQueryable<StudentProject> query) =>
            query.Where(p => p.Status == SubmissionStatus.Approved);
    }
}
