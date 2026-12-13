using System.ComponentModel.DataAnnotations;

namespace StudentProjectPapers.Models
{
    public class SubmitProjectViewModel
    {
        public int Id { get; set; }

        // Shown on the form but always taken from the account on the server.
        public string? StudentName { get; set; }
        public string? Department { get; set; }

        [StringLength(30)]
        [RegularExpression(@"^[A-Za-z0-9\-]{3,30}$", ErrorMessage = "LCID may contain letters, digits and dashes only.")]
        [Display(Name = "LCID / Student ID")]
        public string? LCID { get; set; }

        [Required]
        [StringLength(300)]
        [Display(Name = "Project Title")]
        public string ProjectTitle { get; set; } = string.Empty;

        [Required]
        [Display(Name = "Category")]
        public string Category { get; set; } = string.Empty;

        [Required]
        [Range(1, 8, ErrorMessage = "Select your semester (1-8).")]
        [Display(Name = "Semester")]
        public int? Semester { get; set; }

        [Required]
        [Range(2000, 2100, ErrorMessage = "Enter a valid academic year, e.g. 2026.")]
        [Display(Name = "Academic Year")]
        public int? Year { get; set; }

        [Required]
        [StringLength(30)]
        [Display(Name = "Batch")]
        public string Batch { get; set; } = string.Empty;

        [Required]
        [StringLength(10000, MinimumLength = 30, ErrorMessage = "Please describe the project in at least 30 characters.")]
        [Display(Name = "Project Description")]
        public string Description { get; set; } = string.Empty;

        [Required]
        [StringLength(500)]
        [Display(Name = "Technologies Used")]
        public string Technologies { get; set; } = string.Empty;

        [Required]
        [StringLength(150)]
        [Display(Name = "Supervisor Name")]
        public string SupervisorName { get; set; } = string.Empty;

        [Display(Name = "Project Report (PDF)")]
        public IFormFile? ReportFile { get; set; }

        [Display(Name = "Screenshots (PNG/JPG, up to 5)")]
        public List<IFormFile>? Screenshots { get; set; }

        [Display(Name = "Source code / supporting files (ZIP, optional)")]
        public IFormFile? SourceFile { get; set; }

        [Display(Name = "Allow other Texas College students to download my report")]
        public bool AllowDownload { get; set; } = true;

        [Display(Name = "This is my own work")]
        public bool AgreeOriginal { get; set; }

        [StringLength(1000)]
        [Display(Name = "Note to reviewer (what did you change?)")]
        public string? Note { get; set; }

        // Resubmission: ids of existing screenshots the student wants to remove.
        public List<int>? RemoveScreenshots { get; set; }

        // Display only (resubmission page)
        public string? CurrentReportName { get; set; }
        public string? CurrentSourceName { get; set; }
        public string? ReviewComment { get; set; }
    }
}
