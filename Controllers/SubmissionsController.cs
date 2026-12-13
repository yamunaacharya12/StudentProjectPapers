using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentProjectPapers.Data;
using StudentProjectPapers.Helpers;
using StudentProjectPapers.Models;

namespace StudentProjectPapers.Controllers
{
    // Student side: submit a project, track its status, read feedback, fix and resubmit.
    [Authorize]
    [AutoValidateAntiforgeryToken]
    public class SubmissionsController : Controller
    {
        private const long MaxRequestBytes = 150L * 1024 * 1024;

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<SubmissionsController> _logger;

        public SubmissionsController(
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext context,
            IWebHostEnvironment env,
            ILogger<SubmissionsController> logger)
        {
            _userManager = userManager;
            _context = context;
            _env = env;
            _logger = logger;
        }

        // ---------------- helpers ----------------

        private async Task<ApplicationUser?> GetApprovedUserAsync()
        {
            var user = await _userManager.GetUserAsync(User);
            return (user != null && user.IsApproved) ? user : null;
        }

        private Task<StudentProject?> GetOwnedAsync(int id, ApplicationUser user) =>
            _context.StudentProjects.FirstOrDefaultAsync(p => p.Id == id && p.UserId == user.Id);

        private void ValidateSubmission(SubmitProjectViewModel model, bool requireReport, int existingScreenshots)
        {
            if (!ProjectCategories.All.Contains(model.Category))
                ModelState.AddModelError(nameof(model.Category), "Select a valid category.");

            if (!model.AgreeOriginal)
                ModelState.AddModelError(nameof(model.AgreeOriginal), "Please confirm that this is your own work.");

            if (model.ReportFile != null && model.ReportFile.Length > 0)
            {
                var error = ProjectStorage.ValidateReport(model.ReportFile);
                if (error != null) ModelState.AddModelError(nameof(model.ReportFile), error);
            }
            else if (requireReport)
            {
                ModelState.AddModelError(nameof(model.ReportFile), "Please choose a PDF report.");
            }

            var shots = model.Screenshots?.Where(f => f != null && f.Length > 0).ToList() ?? new List<IFormFile>();
            if (existingScreenshots + shots.Count > ProjectStorage.MaxScreenshots)
                ModelState.AddModelError(nameof(model.Screenshots), $"You can keep at most {ProjectStorage.MaxScreenshots} screenshots.");
            foreach (var shot in shots)
            {
                var error = ProjectStorage.ValidateScreenshot(shot);
                if (error != null) ModelState.AddModelError(nameof(model.Screenshots), error);
            }

            if (model.SourceFile != null && model.SourceFile.Length > 0)
            {
                var error = ProjectStorage.ValidateSource(model.SourceFile);
                if (error != null) ModelState.AddModelError(nameof(model.SourceFile), error);
            }
        }

        private async Task SaveScreenshotsAsync(int projectId, List<IFormFile>? files, List<string> savedPaths)
        {
            if (files == null) return;
            var dir = ProjectStorage.ScreenshotsDir(_env.ContentRootPath);
            foreach (var file in files.Where(f => f != null && f.Length > 0))
            {
                var saved = await ProjectStorage.SaveAsync(file, dir);
                savedPaths.Add(Path.Combine(dir, saved.StoredName));
                _context.ProjectScreenshots.Add(new ProjectScreenshot
                {
                    ProjectId = projectId,
                    FilePath = saved.StoredName,
                    OriginalFileName = saved.SafeFileName,
                    UploadedDate = DateTime.Now
                });
            }
        }

        // ---------------- dashboard ----------------

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var projects = await _context.StudentProjects
                .Where(p => p.UserId == user.Id)
                .OrderByDescending(p => p.UploadedDate)
                .ToListAsync();
            return View(projects);
        }

        // ---------------- create ----------------

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            ViewBag.LcidLocked = !string.IsNullOrEmpty(user.LCID);
            return View(new SubmitProjectViewModel
            {
                StudentName = user.FullName,
                Department = user.Faculty,
                LCID = user.LCID,
                Year = DateTime.Now.Year,
                AllowDownload = true
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
        public async Task<IActionResult> Create(SubmitProjectViewModel model)
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var lcid = user.LCID;
            var lcidLocked = !string.IsNullOrEmpty(lcid);
            if (!lcidLocked)
            {
                lcid = model.LCID?.Trim();
                if (string.IsNullOrEmpty(lcid))
                    ModelState.AddModelError(nameof(model.LCID), "Enter your LCID.");
                else if (await _userManager.Users.AnyAsync(u => u.LCID == lcid && u.Id != user.Id))
                    ModelState.AddModelError(nameof(model.LCID), "This LCID is already registered to another account.");
            }

            ValidateSubmission(model, requireReport: true, existingScreenshots: 0);

            if (!ModelState.IsValid)
            {
                model.StudentName = user.FullName;
                model.Department = user.Faculty;
                ViewBag.LcidLocked = lcidLocked;
                return View(model);
            }

            var savedPaths = new List<string>();
            try
            {
                var projectsDir = ProjectStorage.ProjectsDir(_env.ContentRootPath);

                var report = await ProjectStorage.SaveAsync(model.ReportFile!, projectsDir);
                savedPaths.Add(Path.Combine(projectsDir, report.StoredName));

                if (await _context.StudentProjects.AnyAsync(p => p.UserId == user.Id && p.FileHash == report.Hash))
                {
                    ProjectStorage.TryDelete(Path.Combine(projectsDir, report.StoredName));
                    ModelState.AddModelError(nameof(model.ReportFile), "You have already submitted this exact report.");
                    model.StudentName = user.FullName;
                    model.Department = user.Faculty;
                    ViewBag.LcidLocked = lcidLocked;
                    return View(model);
                }

                string? sourceStored = null, sourceName = null;
                if (model.SourceFile != null && model.SourceFile.Length > 0)
                {
                    var source = await ProjectStorage.SaveAsync(model.SourceFile, projectsDir);
                    savedPaths.Add(Path.Combine(projectsDir, source.StoredName));
                    sourceStored = source.StoredName;
                    sourceName = source.SafeFileName;
                }

                if (!lcidLocked)
                {
                    user.LCID = lcid;
                    await _userManager.UpdateAsync(user);
                }

                var project = new StudentProject
                {
                    LCID = lcid!,
                    StudentName = user.FullName,
                    SubmittedDate = DateTime.Today,
                    ProjectTitle = model.ProjectTitle.Trim(),
                    Description = model.Description.Trim(),
                    FilePath = report.StoredName,
                    OriginalFileName = report.SafeFileName,
                    UploadedDate = DateTime.Now,
                    SupervisorName = model.SupervisorName.Trim(),
                    Department = user.Faculty,
                    Year = model.Year!.Value,
                    UserId = user.Id,
                    Status = SubmissionStatus.Pending,
                    Category = model.Category,
                    Technologies = model.Technologies.Trim(),
                    Semester = model.Semester,
                    Batch = model.Batch.Trim(),
                    Version = 1,
                    AllowDownload = model.AllowDownload,
                    FileHash = report.Hash,
                    SourceFilePath = sourceStored,
                    SourceOriginalFileName = sourceName
                };

                _context.StudentProjects.Add(project);
                await _context.SaveChangesAsync();

                _context.ProjectVersions.Add(new ProjectVersion
                {
                    ProjectId = project.Id,
                    VersionNumber = 1,
                    FilePath = report.StoredName,
                    OriginalFileName = report.SafeFileName,
                    FileHash = report.Hash,
                    SourceFilePath = sourceStored,
                    SourceOriginalFileName = sourceName,
                    UploadedDate = DateTime.Now,
                    UploadedByUserId = user.Id,
                    Note = "First submission"
                });

                await SaveScreenshotsAsync(project.Id, model.Screenshots, savedPaths);
                ProjectLogHelper.Add(_context, project.Id, "Submitted", user, "Version 1 submitted for review.");
                await _context.SaveChangesAsync();

                TempData["Success"] = "Your project was submitted. An admin will review it soon.";
                return RedirectToAction(nameof(Details), new { id = project.Id });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Project submission failed for {Email}", user.Email);
                foreach (var path in savedPaths) ProjectStorage.TryDelete(path);
                ModelState.AddModelError(string.Empty, "Something went wrong while saving your project. Please try again.");
                model.StudentName = user.FullName;
                model.Department = user.Faculty;
                ViewBag.LcidLocked = lcidLocked;
                return View(model);
            }
        }

        // ---------------- details ----------------

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var project = await GetOwnedAsync(id, user);
            if (project == null) return NotFound();

            ViewBag.Screenshots = await _context.ProjectScreenshots
                .Where(s => s.ProjectId == id).OrderBy(s => s.Id).ToListAsync();
            ViewBag.Versions = await _context.ProjectVersions
                .Where(v => v.ProjectId == id).OrderByDescending(v => v.VersionNumber).ToListAsync();
            ViewBag.Logs = await _context.ProjectLogs
                .Where(l => l.ProjectId == id && l.VisibleToStudent)
                .OrderByDescending(l => l.Timestamp).ToListAsync();
            return View(project);
        }

        // ---------------- resubmit (only when corrections were requested) ----------------

        [HttpGet]
        public async Task<IActionResult> Resubmit(int id)
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var project = await GetOwnedAsync(id, user);
            if (project == null) return NotFound();

            if (project.Status != SubmissionStatus.CorrectionRequired)
            {
                TempData["Error"] = "This submission can only be edited when the admin has requested corrections.";
                return RedirectToAction(nameof(Details), new { id });
            }

            ViewBag.Screenshots = await _context.ProjectScreenshots.Where(s => s.ProjectId == id).ToListAsync();
            return View(ToViewModel(project));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
        public async Task<IActionResult> Resubmit(SubmitProjectViewModel model)
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var project = await GetOwnedAsync(model.Id, user);
            if (project == null) return NotFound();

            if (project.Status != SubmissionStatus.CorrectionRequired)
            {
                TempData["Error"] = "This submission can only be edited when the admin has requested corrections.";
                return RedirectToAction(nameof(Details), new { id = project.Id });
            }

            var existingShots = await _context.ProjectScreenshots.Where(s => s.ProjectId == project.Id).ToListAsync();
            var removeIds = model.RemoveScreenshots ?? new List<int>();
            var keepCount = existingShots.Count(s => !removeIds.Contains(s.Id));

            ValidateSubmission(model, requireReport: false, existingScreenshots: keepCount);

            if (!ModelState.IsValid)
            {
                var vm = ToViewModel(project);
                model.StudentName = vm.StudentName;
                model.Department = vm.Department;
                model.LCID = vm.LCID;
                model.CurrentReportName = vm.CurrentReportName;
                model.CurrentSourceName = vm.CurrentSourceName;
                model.ReviewComment = vm.ReviewComment;
                ViewBag.Screenshots = existingShots;
                return View(model);
            }

            var savedPaths = new List<string>();
            try
            {
                var projectsDir = ProjectStorage.ProjectsDir(_env.ContentRootPath);

                // Make sure the version being replaced is kept in the history.
                var hasCurrent = await _context.ProjectVersions
                    .AnyAsync(v => v.ProjectId == project.Id && v.VersionNumber == project.Version);
                if (!hasCurrent)
                {
                    _context.ProjectVersions.Add(new ProjectVersion
                    {
                        ProjectId = project.Id,
                        VersionNumber = project.Version,
                        FilePath = project.FilePath,
                        OriginalFileName = project.OriginalFileName,
                        FileHash = project.FileHash,
                        SourceFilePath = project.SourceFilePath,
                        SourceOriginalFileName = project.SourceOriginalFileName,
                        UploadedDate = project.UploadedDate,
                        UploadedByUserId = user.Id
                    });
                }

                var newReport = model.ReportFile != null && model.ReportFile.Length > 0;
                var newSource = model.SourceFile != null && model.SourceFile.Length > 0;

                if (newReport || newSource)
                {
                    string storedReport = project.FilePath, reportName = project.OriginalFileName;
                    string? reportHash = project.FileHash;
                    string? storedSource = project.SourceFilePath, sourceName = project.SourceOriginalFileName;

                    if (newReport)
                    {
                        var report = await ProjectStorage.SaveAsync(model.ReportFile!, projectsDir);
                        savedPaths.Add(Path.Combine(projectsDir, report.StoredName));
                        storedReport = report.StoredName;
                        reportName = report.SafeFileName;
                        reportHash = report.Hash;
                    }

                    if (newSource)
                    {
                        var source = await ProjectStorage.SaveAsync(model.SourceFile!, projectsDir);
                        savedPaths.Add(Path.Combine(projectsDir, source.StoredName));
                        storedSource = source.StoredName;
                        sourceName = source.SafeFileName;
                    }

                    project.Version += 1;
                    project.FilePath = storedReport;
                    project.OriginalFileName = reportName;
                    project.FileHash = reportHash;
                    project.SourceFilePath = storedSource;
                    project.SourceOriginalFileName = sourceName;

                    _context.ProjectVersions.Add(new ProjectVersion
                    {
                        ProjectId = project.Id,
                        VersionNumber = project.Version,
                        FilePath = storedReport,
                        OriginalFileName = reportName,
                        FileHash = reportHash,
                        SourceFilePath = storedSource,
                        SourceOriginalFileName = sourceName,
                        UploadedDate = DateTime.Now,
                        UploadedByUserId = user.Id,
                        Note = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim()
                    });
                }

                // Remove screenshots the student unticked.
                var shotsToRemove = existingShots.Where(s => removeIds.Contains(s.Id)).ToList();
                var screenshotsDir = ProjectStorage.ScreenshotsDir(_env.ContentRootPath);
                var filesToDeleteAfterSave = shotsToRemove
                    .Select(s => ProjectStorage.ResolveScreenshotFile(_env.ContentRootPath, s.FilePath)).ToList();
                _context.ProjectScreenshots.RemoveRange(shotsToRemove);
                await SaveScreenshotsAsync(project.Id, model.Screenshots, savedPaths);

                project.ProjectTitle = model.ProjectTitle.Trim();
                project.Description = model.Description.Trim();
                project.SupervisorName = model.SupervisorName.Trim();
                project.Year = model.Year!.Value;
                project.Category = model.Category;
                project.Technologies = model.Technologies.Trim();
                project.Semester = model.Semester;
                project.Batch = model.Batch.Trim();
                project.AllowDownload = model.AllowDownload;
                project.Status = SubmissionStatus.Pending;
                project.ReviewComment = null;
                project.UploadedDate = DateTime.Now;

                ProjectLogHelper.Add(_context, project.Id, "Resubmitted", user,
                    string.IsNullOrWhiteSpace(model.Note) ? $"Version {project.Version} resubmitted." : model.Note.Trim());
                await _context.SaveChangesAsync();

                foreach (var path in filesToDeleteAfterSave) ProjectStorage.TryDelete(path);

                TempData["Success"] = "Your corrections were submitted for review again.";
                return RedirectToAction(nameof(Details), new { id = project.Id });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Resubmission failed for project {Id}", project.Id);
                foreach (var path in savedPaths) ProjectStorage.TryDelete(path);
                TempData["Error"] = "Something went wrong while saving your changes. Please try again.";
                return RedirectToAction(nameof(Resubmit), new { id = project.Id });
            }
        }

        private static SubmitProjectViewModel ToViewModel(StudentProject p) => new()
        {
            Id = p.Id,
            StudentName = p.StudentName,
            Department = p.Department,
            LCID = p.LCID,
            ProjectTitle = p.ProjectTitle,
            Category = p.Category ?? string.Empty,
            Semester = p.Semester,
            Year = p.Year == 0 ? null : p.Year,
            Batch = p.Batch ?? string.Empty,
            Description = p.Description,
            Technologies = p.Technologies ?? string.Empty,
            SupervisorName = p.SupervisorName,
            AllowDownload = p.AllowDownload,
            CurrentReportName = p.OriginalFileName,
            CurrentSourceName = p.SourceOriginalFileName,
            ReviewComment = p.ReviewComment
        };

        // ---------------- withdraw ----------------

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Withdraw(int id)
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var project = await GetOwnedAsync(id, user);
            if (project == null) return NotFound();

            if (project.Status == SubmissionStatus.Approved)
            {
                TempData["Error"] = "An approved project can only be removed by an admin.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var versions = await _context.ProjectVersions.Where(v => v.ProjectId == id).ToListAsync();
            var shots = await _context.ProjectScreenshots.Where(s => s.ProjectId == id).ToListAsync();

            var files = new HashSet<string> { ProjectStorage.ResolveProjectFile(_env.ContentRootPath, project.FilePath) };
            if (!string.IsNullOrEmpty(project.SourceFilePath))
                files.Add(ProjectStorage.ResolveProjectFile(_env.ContentRootPath, project.SourceFilePath));
            foreach (var v in versions)
            {
                files.Add(ProjectStorage.ResolveProjectFile(_env.ContentRootPath, v.FilePath));
                if (!string.IsNullOrEmpty(v.SourceFilePath))
                    files.Add(ProjectStorage.ResolveProjectFile(_env.ContentRootPath, v.SourceFilePath));
            }
            foreach (var s in shots)
                files.Add(ProjectStorage.ResolveScreenshotFile(_env.ContentRootPath, s.FilePath));

            _context.ProjectVersions.RemoveRange(versions);
            _context.ProjectScreenshots.RemoveRange(shots);
            _context.StudentProjects.Remove(project);
            ProjectLogHelper.Add(_context, id, "Withdrawn", user, $"'{project.ProjectTitle}' withdrawn by the student.", visibleToStudent: false);
            await _context.SaveChangesAsync();

            foreach (var f in files) ProjectStorage.TryDelete(f);

            TempData["Success"] = "Submission withdrawn.";
            return RedirectToAction(nameof(Index));
        }

        // ---------------- files (owner only) ----------------

        [HttpGet]
        public async Task<IActionResult> DownloadReport(int id, int? versionId)
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var project = await GetOwnedAsync(id, user);
            if (project == null) return NotFound();

            string stored = project.FilePath, name = project.OriginalFileName;
            if (versionId.HasValue)
            {
                var version = await _context.ProjectVersions
                    .FirstOrDefaultAsync(v => v.Id == versionId.Value && v.ProjectId == id);
                if (version == null) return NotFound();
                stored = version.FilePath;
                name = version.OriginalFileName;
            }

            var path = ProjectStorage.ResolveProjectFile(_env.ContentRootPath, stored);
            if (!System.IO.File.Exists(path)) return NotFound();
            return PhysicalFile(path, ProjectStorage.ContentTypeFor(path), name);
        }

        [HttpGet]
        public async Task<IActionResult> Screenshot(int id)
        {
            var user = await GetApprovedUserAsync();
            if (user == null) return Forbid();

            var shot = await _context.ProjectScreenshots.FindAsync(id);
            if (shot == null) return NotFound();

            var project = await GetOwnedAsync(shot.ProjectId, user);
            if (project == null) return NotFound();

            var path = ProjectStorage.ResolveScreenshotFile(_env.ContentRootPath, shot.FilePath);
            if (!System.IO.File.Exists(path)) return NotFound();
            return PhysicalFile(path, ProjectStorage.ContentTypeFor(path));
        }
    }
}
