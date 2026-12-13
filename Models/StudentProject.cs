using System.ComponentModel.DataAnnotations;

namespace StudentProjectPapers.Models
{
    // Approved = 0 on purpose: every project that already exists in your database
    // (including everything an admin uploaded) automatically becomes "Approved" when the
    // migration adds this column, so nothing disappears from the repository.
    public enum SubmissionStatus
    {
        Approved = 0,
        Pending = 1,
        UnderReview = 2,
        CorrectionRequired = 3,
        Rejected = 4
    }

    public static class SubmissionStatusExtensions
    {
        public static string Label(this SubmissionStatus s) => s switch
        {
            SubmissionStatus.Approved => "Approved",
            SubmissionStatus.Pending => "Pending",
            SubmissionStatus.UnderReview => "Under Review",
            SubmissionStatus.CorrectionRequired => "Correction Required",
            SubmissionStatus.Rejected => "Rejected",
            _ => s.ToString()
        };

        public static string BadgeClass(this SubmissionStatus s) => s switch
        {
            SubmissionStatus.Approved => "bg-success",
            SubmissionStatus.Pending => "bg-warning text-dark",
            SubmissionStatus.UnderReview => "bg-info text-dark",
            SubmissionStatus.CorrectionRequired => "bg-primary",
            SubmissionStatus.Rejected => "bg-danger",
            _ => "bg-secondary"
        };
    }

    public static class ProjectCategories
    {
        public static readonly string[] All =
        {
            "Final Year Project",
            "Internship Report",
            "Project Report",
            "Academic Project",
            "Research Document"
        };
    }

    public class StudentProject
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [Display(Name = "LCID")]
        public required string LCID { get; set; }

        [Required]
        [Display(Name = "Student Name")]
        public required string StudentName { get; set; }

        [Required]
        [Display(Name = "Submitted Date")]
        [DataType(DataType.Date)]
        public DateTime SubmittedDate { get; set; }

        [Required]
        [Display(Name = "Project Title")]
        public required string ProjectTitle { get; set; }

        [Display(Name = "Project Description")]
        [StringLength(10000)]
        public string Description { get; set; } = string.Empty;

        [Required]
        public required string FilePath { get; set; }

        [Required]
        public required string OriginalFileName { get; set; }

        public DateTime UploadedDate { get; set; }

        [Display(Name = "Supervisor Name")]
        public string SupervisorName { get; set; } = string.Empty;

        [Display(Name = "Department")]
        public string Department { get; set; } = string.Empty;

        [Display(Name = "Year")]
        public int Year { get; set; }

        public string? UserId { get; set; }

        // ---------- Academic repository fields (all optional so old rows stay valid) ----------

        public SubmissionStatus Status { get; set; } = SubmissionStatus.Approved;

        [StringLength(60)]
        public string? Category { get; set; }

        [StringLength(500)]
        public string? Technologies { get; set; }

        public int? Semester { get; set; }

        [StringLength(30)]
        public string? Batch { get; set; }

        public int Version { get; set; } = 1;

        // The student's permission to let other students download the report.
        public bool AllowDownload { get; set; } = true;

        public string? ReviewComment { get; set; }
        public DateTime? ReviewedDate { get; set; }
        public string? ReviewedByUserId { get; set; }

        // SHA-256 of the main report file, used to detect duplicate submissions.
        [StringLength(64)]
        public string? FileHash { get; set; }

        // Optional source code / supporting files (ZIP). Never shown in the public repository.
        public string? SourceFilePath { get; set; }
        public string? SourceOriginalFileName { get; set; }
    }

    // One row per screenshot image (stored privately, served through an authorized action).
    public class ProjectScreenshot
    {
        [Key]
        public int Id { get; set; }
        public int ProjectId { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public string OriginalFileName { get; set; } = string.Empty;
        public DateTime UploadedDate { get; set; } = DateTime.Now;
    }

    // Every report file ever submitted for a project. The newest version is also stored on
    // StudentProject itself; older versions stay here so nothing is lost on resubmission.
    public class ProjectVersion
    {
        [Key]
        public int Id { get; set; }
        public int ProjectId { get; set; }
        public int VersionNumber { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public string OriginalFileName { get; set; } = string.Empty;
        public string? FileHash { get; set; }
        public string? SourceFilePath { get; set; }
        public string? SourceOriginalFileName { get; set; }
        public DateTime UploadedDate { get; set; } = DateTime.Now;
        public string? UploadedByUserId { get; set; }
        public string? Note { get; set; }
    }

    // Upload / review / download / modification history.
    public class ProjectLog
    {
        [Key]
        public int Id { get; set; }
        public int ProjectId { get; set; }
        public string Action { get; set; } = string.Empty;
        public string? ActorUserId { get; set; }
        public string? ActorName { get; set; }
        public string? Details { get; set; }
        public bool VisibleToStudent { get; set; } = true;
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }
}
