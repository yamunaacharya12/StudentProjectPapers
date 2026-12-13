using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentProjectPapers.Data;
using StudentProjectPapers.Helpers;
using StudentProjectPapers.Models;
using StudentProjectPapers.Services;

namespace StudentProjectPapers.Controllers
{
    // Admin side: review student submissions (approve / reject / request corrections).
    // Faculty admins only see their own faculty. admin@ ("All") and Master_Admin see everything.
    [Authorize(Roles = "Admin,Master_Admin")]
    [AutoValidateAntiforgeryToken]
    public class ReviewController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly IEmailService _emailService;
        private readonly ILogger<ReviewController> _logger;

        public ReviewController(
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext context,
            IWebHostEnvironment env,
            IEmailService emailService,
            ILogger<ReviewController> logger)
        {
            _userManager = userManager;
            _context = context;
            _env = env;
            _emailService = emailService;
            _logger = logger;
        }

        // Returns null when the admin may see every faculty.
        private async Task<string[]?> ScopeAsync(ApplicationUser admin)
        {
            if (User.IsInRole("Master_Admin")) return null;
            if (string.IsNullOrEmpty(admin.Faculty) || admin.Faculty == "All") return null;
            return FacultyHelper.GetManagedFaculties(admin.Faculty);
        }

        // Student-submitted projects only (admin-uploaded historical projects have no Pending state).
        private IQueryable<StudentProject> Scoped(string[]? faculties)
        {
            var q = _context.StudentProjects.AsQueryable();
            if (faculties != null) q = q.Where(p => faculties.Contains(p.Department));
            return q;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? status, string? q)
        {
            var admin = await _userManager.GetUserAsync(User);
            if (admin == null) return Challenge();
            var faculties = await ScopeAsync(admin);
            ViewBag.DashboardAction = AdminController.GetDashboardActionForFaculty(admin.Faculty);
            var all = Scoped(faculties);

            ViewBag.CountPending = await all.CountAsync(p => p.Status == SubmissionStatus.Pending);
            ViewBag.CountUnderReview = await all.CountAsync(p => p.Status == SubmissionStatus.UnderReview);
            ViewBag.CountCorrection = await all.CountAsync(p => p.Status == SubmissionStatus.CorrectionRequired);
            ViewBag.CountRejected = await all.CountAsync(p => p.Status == SubmissionStatus.Rejected);
            ViewBag.CountApproved = await all.CountAsync(p => p.Status == SubmissionStatus.Approved);

            // Repository counts (approved only) by department, batch and year.
            var approved = all.Where(p => p.Status == SubmissionStatus.Approved);
            ViewBag.ByDepartment = await approved.GroupBy(p => p.Department)
                .Select(g => new { Key = g.Key, Count = g.Count() }).OrderBy(x => x.Key).ToListAsync();
            ViewBag.ByBatch = await approved.Where(p => p.Batch != null && p.Batch != "")
                .GroupBy(p => p.Batch!).Select(g => new { Key = g.Key, Count = g.Count() })
                .OrderBy(x => x.Key).ToListAsync();
            ViewBag.ByYear = await approved.GroupBy(p => p.Year)
                .Select(g => new { Key = g.Key, Count = g.Count() }).OrderByDescending(x => x.Key).ToListAsync();

            // Default tab = things that need attention.
            var list = all.Where(p => p.UserId != null);
            SubmissionStatus? filter = null;
            if (!string.IsNullOrEmpty(status) && Enum.TryParse<SubmissionStatus>(status, out var parsed))
                filter = parsed;

            if (filter.HasValue)
                list = list.Where(p => p.Status == filter.Value);
            else if (status != "All")
                list = list.Where(p => p.Status == SubmissionStatus.Pending || p.Status == SubmissionStatus.UnderReview);

            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                list = list.Where(p => p.ProjectTitle.Contains(term) || p.StudentName.Contains(term) || p.LCID.Contains(term));
            }

            ViewBag.Status = status ?? "";
            ViewBag.Query = q;
            var items = await list.OrderBy(p => p.UploadedDate).Take(300).ToListAsync();
            return View(items);
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var admin = await _userManager.GetUserAsync(User);
            if (admin == null) return Challenge();
            var faculties = await ScopeAsync(admin);

            ViewBag.DashboardAction = AdminController.GetDashboardActionForFaculty(admin.Faculty);
            var project = await Scoped(faculties).FirstOrDefaultAsync(p => p.Id == id);
            if (project == null) return NotFound();

            if (project.Status == SubmissionStatus.Pending)
            {
                project.Status = SubmissionStatus.UnderReview;
                ProjectLogHelper.Add(_context, id, "Under review", admin, "Opened by an admin for review.");
                await _context.SaveChangesAsync();
            }

            ViewBag.Screenshots = await _context.ProjectScreenshots.Where(s => s.ProjectId == id).OrderBy(s => s.Id).ToListAsync();
            ViewBag.Versions = await _context.ProjectVersions.Where(v => v.ProjectId == id).OrderByDescending(v => v.VersionNumber).ToListAsync();
            ViewBag.Logs = await _context.ProjectLogs.Where(l => l.ProjectId == id).OrderByDescending(l => l.Timestamp).ToListAsync();

            // Duplicate detection: same file hash, or same title, in another project.
            var title = project.ProjectTitle;
            var hash = project.FileHash;
            ViewBag.Duplicates = await _context.StudentProjects
                .Where(p => p.Id != id &&
                    ((hash != null && p.FileHash == hash) || p.ProjectTitle == title))
                .Select(p => new DuplicateInfo
                {
                    Id = p.Id,
                    ProjectTitle = p.ProjectTitle,
                    StudentName = p.StudentName,
                    Department = p.Department,
                    Year = p.Year,
                    SameFile = hash != null && p.FileHash == hash
                })
                .Take(10).ToListAsync();

            ViewBag.Student = project.UserId == null ? null : await _userManager.FindByIdAsync(project.UserId);
            return View(project);
        }

        public class DuplicateInfo
        {
            public int Id { get; set; }
            public string ProjectTitle { get; set; } = "";
            public string StudentName { get; set; } = "";
            public string Department { get; set; } = "";
            public int Year { get; set; }
            public bool SameFile { get; set; }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Decide(int id, string decision, string? comment)
        {
            var admin = await _userManager.GetUserAsync(User);
            if (admin == null) return Challenge();
            var faculties = await ScopeAsync(admin);

            var project = await Scoped(faculties).FirstOrDefaultAsync(p => p.Id == id);
            if (project == null) return NotFound();

            comment = comment?.Trim();
            SubmissionStatus newStatus;
            string action;
            switch (decision)
            {
                case "approve": newStatus = SubmissionStatus.Approved; action = "Approved"; break;
                case "correct": newStatus = SubmissionStatus.CorrectionRequired; action = "Corrections requested"; break;
                case "reject": newStatus = SubmissionStatus.Rejected; action = "Rejected"; break;
                case "review": newStatus = SubmissionStatus.UnderReview; action = "Under review"; break;
                default: return BadRequest();
            }

            if ((decision == "correct" || decision == "reject") && string.IsNullOrWhiteSpace(comment))
            {
                TempData["Error"] = "Please write a reason so the student knows what to fix.";
                return RedirectToAction(nameof(Details), new { id });
            }

            project.Status = newStatus;
            project.ReviewComment = string.IsNullOrWhiteSpace(comment) ? null : comment;
            project.ReviewedDate = DateTime.Now;
            project.ReviewedByUserId = admin.Id;
            ProjectLogHelper.Add(_context, id, action, admin, comment);
            await _context.SaveChangesAsync();

            // Email the student (a mail failure must never undo the decision).
            if (project.UserId != null && decision != "review")
            {
                try
                {
                    var student = await _userManager.FindByIdAsync(project.UserId);
                    if (student?.Email != null)
                    {
                        var safeTitle = System.Net.WebUtility.HtmlEncode(project.ProjectTitle);
                        var safeComment = System.Net.WebUtility.HtmlEncode(comment ?? "");
                        var body = $"<p>Hello {System.Net.WebUtility.HtmlEncode(student.FullName)},</p>" +
                                   $"<p>Your project <strong>{safeTitle}</strong> status is now: <strong>{newStatus.Label()}</strong>.</p>" +
                                   (string.IsNullOrEmpty(safeComment) ? "" : $"<p>Reviewer comment: {safeComment}</p>") +
                                   "<p>Log in to see the details.</p>";
                        await _emailService.SendEmailAsync(student.Email, $"Project {newStatus.Label()} - Texas Library", body);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not email student about project {Id}", id);
                }
            }

            TempData["Success"] = $"Project marked as {newStatus.Label()}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddComment(int id, string comment, bool visibleToStudent)
        {
            var admin = await _userManager.GetUserAsync(User);
            if (admin == null) return Challenge();
            var faculties = await ScopeAsync(admin);
            var project = await Scoped(faculties).FirstOrDefaultAsync(p => p.Id == id);
            if (project == null) return NotFound();

            if (!string.IsNullOrWhiteSpace(comment))
            {
                ProjectLogHelper.Add(_context, id, "Comment", admin, comment.Trim(), visibleToStudent);
                await _context.SaveChangesAsync();
            }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Download(int id, int? versionId, bool source = false)
        {
            var admin = await _userManager.GetUserAsync(User);
            if (admin == null) return Challenge();
            var faculties = await ScopeAsync(admin);
            var project = await Scoped(faculties).FirstOrDefaultAsync(p => p.Id == id);
            if (project == null) return NotFound();

            string? stored = source ? project.SourceFilePath : project.FilePath;
            string? name = source ? project.SourceOriginalFileName : project.OriginalFileName;
            if (versionId.HasValue)
            {
                var v = await _context.ProjectVersions.FirstOrDefaultAsync(x => x.Id == versionId.Value && x.ProjectId == id);
                if (v == null) return NotFound();
                stored = source ? v.SourceFilePath : v.FilePath;
                name = source ? v.SourceOriginalFileName : v.OriginalFileName;
            }
            if (string.IsNullOrEmpty(stored)) return NotFound();

            var path = ProjectStorage.ResolveProjectFile(_env.ContentRootPath, stored);
            if (!System.IO.File.Exists(path)) return NotFound();

            ProjectLogHelper.Add(_context, id, source ? "Source downloaded" : "Report downloaded", admin, null, visibleToStudent: false);
            await _context.SaveChangesAsync();
            return PhysicalFile(path, ProjectStorage.ContentTypeFor(path), name ?? Path.GetFileName(path));
        }

        [HttpGet]
        public async Task<IActionResult> Screenshot(int id)
        {
            var admin = await _userManager.GetUserAsync(User);
            if (admin == null) return Challenge();
            var faculties = await ScopeAsync(admin);

            var shot = await _context.ProjectScreenshots.FindAsync(id);
            if (shot == null) return NotFound();
            var allowed = await Scoped(faculties).AnyAsync(p => p.Id == shot.ProjectId);
            if (!allowed) return NotFound();

            var path = ProjectStorage.ResolveScreenshotFile(_env.ContentRootPath, shot.FilePath);
            if (!System.IO.File.Exists(path)) return NotFound();
            return PhysicalFile(path, ProjectStorage.ContentTypeFor(path));
        }
    }
}