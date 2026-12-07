using System.ComponentModel.DataAnnotations;

namespace StudentProjectPapers.Models
{
    public class EditProjectViewModel
    {
        public int Id { get; set; }

        [Required]
        [Display(Name = "LCID")]
        public string LCID { get; set; } = string.Empty;

        [Required]
        [Display(Name = "Student Name")]
        public string StudentName { get; set; } = string.Empty;

        [Required]
        [Display(Name = "Submitted Date")]
        [DataType(DataType.Date)]
        public DateTime SubmittedDate { get; set; }

        [Required]
        [Display(Name = "Project Title")]
        public string ProjectTitle { get; set; } = string.Empty;

        [Display(Name = "Project Description")]
        [StringLength(10000)]
        public string? Description { get; set; }

        [Display(Name = "Supervisor Name")]
        public string? SupervisorName { get; set; }

        [Display(Name = "Department")]
        public string? Department { get; set; }

        [Display(Name = "Year")]
        public int Year { get; set; }

        // Shown on the page only; never posted back as a trusted value.
        public string? CurrentFileName { get; set; }

        // Optional: only used when the admin wants to replace the PDF.
        [Display(Name = "Replace file (optional)")]
        public IFormFile? PdfFile { get; set; }
    }
}