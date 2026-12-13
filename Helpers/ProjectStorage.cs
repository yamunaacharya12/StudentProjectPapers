using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using SixLabors.ImageSharp;
using StudentProjectPapers.Models;

namespace StudentProjectPapers.Helpers
{
    // Shared, security-checked file handling for project submissions.
    // All files live under private-uploads/ (outside wwwroot) and are only ever served
    // through controller actions that check who is asking.
    public static class ProjectStorage
    {
        public const long MaxReportBytes = 20L * 1024 * 1024;
        public const long MaxScreenshotBytes = 5L * 1024 * 1024;
        public const long MaxSourceBytes = 100L * 1024 * 1024;
        public const int MaxScreenshots = 5;

        public static string ProjectsDir(string contentRoot) =>
            Path.Combine(contentRoot, "private-uploads", "projects");

        public static string ScreenshotsDir(string contentRoot) =>
            Path.Combine(contentRoot, "private-uploads", "screenshots");

        // ---------- validation (returns an error message, or null when the file is fine) ----------

        public static string? ValidateReport(IFormFile file)
        {
            if (file == null || file.Length == 0) return "Please choose a PDF report.";
            if (!HasExtension(file, ".pdf")) return "The report must be a PDF file.";
            if (file.Length > MaxReportBytes) return "The report must not exceed 20MB.";
            return StartsWith(file, new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D })
                ? null : "The report is not a valid PDF.";
        }

        public static string? ValidateSource(IFormFile file)
        {
            if (!HasExtension(file, ".zip")) return "Source files must be uploaded as a ZIP file.";
            if (file.Length > MaxSourceBytes) return "The ZIP file must not exceed 100MB.";
            return StartsWith(file, new byte[] { 0x50, 0x4B, 0x03, 0x04 })
                ? null : "The source file is not a valid ZIP.";
        }

        public static string? ValidateScreenshot(IFormFile file)
        {
            if (!HasExtension(file, ".png", ".jpg", ".jpeg"))
                return $"Screenshot '{SafeName(file.FileName)}' must be a PNG or JPG image.";
            if (file.Length > MaxScreenshotBytes)
                return $"Screenshot '{SafeName(file.FileName)}' must not exceed 5MB.";

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            var okSignature = ext == ".png"
                ? StartsWith(file, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
                : StartsWith(file, new byte[] { 0xFF, 0xD8, 0xFF });
            if (!okSignature)
                return $"Screenshot '{SafeName(file.FileName)}' is not a valid image.";

            try
            {
                using var stream = file.OpenReadStream();
                var info = Image.Identify(stream);
                if (info == null) return $"Screenshot '{SafeName(file.FileName)}' is not a valid image.";
            }
            catch
            {
                return $"Screenshot '{SafeName(file.FileName)}' is not a valid image.";
            }
            return null;
        }

        private static bool HasExtension(IFormFile file, params string[] allowed)
        {
            var ext = Path.GetExtension(file.FileName ?? string.Empty);
            return !string.IsNullOrEmpty(ext) &&
                   allowed.Contains(ext, StringComparer.OrdinalIgnoreCase);
        }

        private static bool StartsWith(IFormFile file, byte[] signature)
        {
            using var stream = file.OpenReadStream();
            var header = new byte[signature.Length];
            var read = stream.Read(header, 0, header.Length);
            return read == signature.Length && header.SequenceEqual(signature);
        }

        // ---------- saving ----------

        // Letters, digits, dash, underscore and dot only; no directory parts.
        public static string SafeName(string? fileName)
        {
            var name = Path.GetFileName(fileName ?? string.Empty);
            var cleaned = new string(name.Select(c =>
                char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '_').ToArray()).Trim('.');
            return string.IsNullOrEmpty(cleaned) ? "file" : cleaned;
        }

        // Saves the upload under a GUID-led name. Returns the stored name, the safe display
        // name and the SHA-256 hash of the content.
        public static async Task<(string StoredName, string SafeFileName, string Hash)> SaveAsync(
            IFormFile file, string directory)
        {
            Directory.CreateDirectory(directory);

            var safe = SafeName(file.FileName);
            var stored = $"{Guid.NewGuid()}_{safe}";
            var path = Path.Combine(directory, stored);

            if (!IsInside(path, directory))
                throw new InvalidOperationException("Invalid file name.");

            await using (var output = new FileStream(path, FileMode.CreateNew))
            {
                await file.CopyToAsync(output);
            }

            return (stored, safe, HashFile(path));
        }

        public static string HashFormFile(IFormFile file)
        {
            using var stream = file.OpenReadStream();
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        public static string HashFile(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        public static bool IsInside(string fullPath, string directory)
        {
            var file = Path.GetFullPath(fullPath);
            var prefix = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return file.StartsWith(prefix, StringComparison.Ordinal);
        }

        public static void TryDelete(string? path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // A locked or missing file must never break the request.
            }
        }

        // ---------- reading ----------

        // New rows store just the file name; legacy rows stored "/uploads/<file>".
        public static string ResolveProjectFile(string contentRoot, string? stored)
        {
            var value = stored ?? string.Empty;
            var name = value.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)
                ? value.Substring("/uploads/".Length)
                : value;
            name = Path.GetFileName(name.TrimStart('/'));
            return Path.Combine(ProjectsDir(contentRoot), name);
        }

        public static string ResolveScreenshotFile(string contentRoot, string? stored) =>
            Path.Combine(ScreenshotsDir(contentRoot), Path.GetFileName(stored ?? string.Empty));

        public static string ContentTypeFor(string path) =>
            Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".pdf" => "application/pdf",
                ".zip" => "application/zip",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                _ => "application/octet-stream"
            };
    }
}
