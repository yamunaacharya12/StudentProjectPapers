using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentProjectPapers.Data;
using StudentProjectPapers.Helpers;
using StudentProjectPapers.Models;

namespace StudentProjectPapers.Controllers
{
    // The academic project repository. Only APPROVED projects appear here, for logged-in users.
    [Authorize]
    public class RepositoryController : Controller
    {
        // false = students/staff only see their own faculty (same as the old Browse page).
        // true  = everyone logged in can browse every faculty's approved projects.
        private const bool ShareAcrossFaculties = false;
        private const int PageSize = 12;

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _env;

        public RepositoryController(UserManager<ApplicationUser> userManager,
            ApplicationDbContext context, IWebHostEnvironment env)
        {
            _userManager = userManager;
            _context = context;
            _env = env;
        }

        private bool IsAdmin => User.IsInRole("Admin") || User.IsInRole("Master_Admin");

        // null = no faculty restriction
        private string[]? VisibleFaculties(ApplicationUser user)
        {
            if (ShareAcrossFaculties || User.IsInRole("Master_Admin")) return null;
            if (string.IsNullOrEmpty(user.Faculty) || user.Faculty == "All") return null;
            return FacultyHelper.GetManagedFaculties(user.Faculty);
        }

        private IQueryable<StudentProject> Visible(ApplicationUser user)
        {
            var q = _context.StudentProjects.Approved();
            var faculties = VisibleFaculties(user);
            if (faculties != null) q = q.Where(p => faculties.Contains(p.Department));
            return q;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? q, string? faculty, int? semester, int? year,
            string? batch, string? category, string? technology, int page = 1)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || (!user.IsApproved && !IsAdmin)) return Forbid();

            var baseQuery = Visible(user);
            var query = baseQuery;

            if (!string.IsNullOrWhiteSpace(q))
            {
                var t = q.Trim();
                query = query.Where(p => p.ProjectTitle.Contains(t) || p.StudentName.Contains(t) ||
                    p.Description.Contains(t) || (p.Technologies != null && p.Technologies.Contains(t)) ||
                    p.SupervisorName.Contains(t));
            }
            if (!string.IsNullOrWhiteSpace(faculty)) query = query.Where(p => p.Department == faculty);
            if (semester.HasValue) query = query.Where(p => p.Semester == semester);
            if (year.HasValue) query = query.Where(p => p.Year == year);
            if (!string.IsNullOrWhiteSpace(batch)) query = query.Where(p => p.Batch == batch);
            if (!string.IsNullOrWhiteSpace(category)) query = query.Where(p => p.Category == category);
            if (!string.IsNullOrWhiteSpace(technology))
                query = query.Where(p => p.Technologies != null && p.Technologies.Contains(technology.Trim()));

            var total = await query.CountAsync();
            var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            page = Math.Clamp(page, 1, totalPages);

            var projects = await query
                .OrderByDescending(p => p.Year).ThenByDescending(p => p.UploadedDate)
                .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();

            var ids = projects.Select(p => p.Id).ToList();
            var thumbs = await _context.ProjectScreenshots
                .Where(s => ids.Contains(s.ProjectId))
                .GroupBy(s => s.ProjectId)
                .Select(g => new { ProjectId = g.Key, ScreenshotId = g.Min(s => s.Id) })
                .ToDictionaryAsync(x => x.ProjectId, x => x.ScreenshotId);

            ViewBag.Thumbs = thumbs;
            ViewBag.Total = total;
            ViewBag.Page = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.Faculties = await baseQuery.Select(p => p.Department).Distinct().OrderBy(x => x).ToListAsync();
            ViewBag.Years = await baseQuery.Select(p => p.Year).Distinct().OrderByDescending(x => x).ToListAsync();
            ViewBag.Batches = await baseQuery.Where(p => p.Batch != null && p.Batch != "")
                .Select(p => p.Batch!).Distinct().OrderBy(x => x).ToListAsync();
            ViewBag.Q = q; ViewBag.Faculty = faculty; ViewBag.Semester = semester; ViewBag.Year = year;
            ViewBag.Batch = batch; ViewBag.Category = category; ViewBag.Technology = technology;
            return View(projects);
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || (!user.IsApproved && !IsAdmin)) return Forbid();

            var project = await Visible(user).FirstOrDefaultAsync(p => p.Id == id);
            if (project == null) return NotFound();

            ViewBag.Screenshots = await _context.ProjectScreenshots
                .Where(s => s.ProjectId == id).OrderBy(s => s.Id).ToListAsync();
            ViewBag.IsOwner = project.UserId == user.Id;
            ViewBag.HasSource = !string.IsNullOrEmpty(project.SourceFilePath) && (project.UserId == user.Id || IsAdmin);
            return View(project);
        }

        [HttpGet]
        public async Task<IActionResult> Download(int id, bool source = false)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || (!user.IsApproved && !IsAdmin)) return Forbid();

            var project = await Visible(user).FirstOrDefaultAsync(p => p.Id == id);
            if (project == null) return NotFound();

            var isOwner = project.UserId == user.Id;
            string? stored, name;
            if (source)
            {
                // Source/supporting ZIP is never public: owner and admins only.
                if (!(isOwner || IsAdmin)) return Forbid();
                stored = project.SourceFilePath;
                name = project.SourceOriginalFileName;
            }
            else
            {
                if (!project.AllowDownload && !isOwner && !IsAdmin)
                {
                    TempData["Error"] = "The author has disabled downloads for this project.";
                    return RedirectToAction(nameof(Details), new { id });
                }
                stored = project.FilePath;
                name = project.OriginalFileName;
            }
            if (string.IsNullOrEmpty(stored)) return NotFound();

            var path = ProjectStorage.ResolveProjectFile(_env.ContentRootPath, stored);
            if (!System.IO.File.Exists(path)) return NotFound();

            ProjectLogHelper.Add(_context, id, source ? "Source downloaded" : "Downloaded", user,
                null, visibleToStudent: false);
            await _context.SaveChangesAsync();

            return PhysicalFile(path, ProjectStorage.ContentTypeFor(path), name ?? Path.GetFileName(path));
        }

        [HttpGet]
        public async Task<IActionResult> Screenshot(int id)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || (!user.IsApproved && !IsAdmin)) return Forbid();

            var shot = await _context.ProjectScreenshots.FindAsync(id);
            if (shot == null) return NotFound();
            if (!await Visible(user).AnyAsync(p => p.Id == shot.ProjectId)) return NotFound();

            var path = ProjectStorage.ResolveScreenshotFile(_env.ContentRootPath, shot.FilePath);
            if (!System.IO.File.Exists(path)) return NotFound();
            Response.Headers["Cache-Control"] = "private, max-age=3600";
            return PhysicalFile(path, ProjectStorage.ContentTypeFor(path));
        }
    }
}
