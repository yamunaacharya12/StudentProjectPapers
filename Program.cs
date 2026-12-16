using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

using StudentProjectPapers.Data;
using StudentProjectPapers.Models;
using StudentProjectPapers.Services;

var builder = WebApplication.CreateBuilder(args);

// -------------------------------------------------------
// Constants
// -------------------------------------------------------

const int LockoutMaxFailedAccessAttempts = 5;
const int LockoutWindowMinutes = 15;

const int LoginRateLimitPermit = 5;
const int LoginRateLimitWindowMinutes = 5;

const int ContactRateLimitPermit = 5;
const int ContactRateLimitWindowMinutes = 1;

const string MissingPlaceholderMarker = "CHANGE_ME_";
const string PlaceholderMarker = "REPLACE_ME_";


// -------------------------------------------------------
// Configuration validation
// -------------------------------------------------------

var connectionString =
    builder.Configuration.GetConnectionString("DefaultConnection");

if (string.IsNullOrWhiteSpace(connectionString) ||
    connectionString.Contains(
        MissingPlaceholderMarker,
        StringComparison.OrdinalIgnoreCase) ||
    connectionString.Contains(
        PlaceholderMarker,
        StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection is missing or invalid. " +
        "Configure it using user-secrets or an environment variable.");
}


var jwtSecret = builder.Configuration["Jwt:SecretKey"]
    ?? throw new InvalidOperationException(
        "Jwt:SecretKey is not configured.");


var jwtIssuer =
    builder.Configuration["Jwt:Issuer"];

var jwtAudience =
    builder.Configuration["Jwt:Audience"];

if (string.IsNullOrWhiteSpace(jwtIssuer))
{
    throw new InvalidOperationException(
        "Jwt:Issuer is not configured.");
}

if (string.IsNullOrWhiteSpace(jwtAudience))
{
    throw new InvalidOperationException(
        "Jwt:Audience is not configured.");
}

if (jwtSecret.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:SecretKey must be at least 32 characters long.");
}


var smtpUsername =
    builder.Configuration["EmailSettings:SmtpUsername"];

var smtpPassword =
    builder.Configuration["EmailSettings:SmtpPassword"];

var smtpMissing =
    string.IsNullOrWhiteSpace(smtpUsername) ||
    string.IsNullOrWhiteSpace(smtpPassword) ||
    smtpUsername.Contains(
        MissingPlaceholderMarker,
        StringComparison.OrdinalIgnoreCase) ||
    smtpUsername.Contains(
        PlaceholderMarker,
        StringComparison.OrdinalIgnoreCase) ||
    smtpPassword.Contains(
        MissingPlaceholderMarker,
        StringComparison.OrdinalIgnoreCase) ||
    smtpPassword.Contains(
        PlaceholderMarker,
        StringComparison.OrdinalIgnoreCase);

if (smtpMissing)
{
    // Do not take the whole site down because email is not configured.
    // Features that send email (password reset, approvals, contact form)
    // will fail until real credentials are set.
    Console.WriteLine(
        "WARNING: SMTP username/password not configured. " +
        "Email sending will not work. Set EmailSettings__SmtpUsername " +
        "and EmailSettings__SmtpPassword (environment variables) or " +
        "use user-secrets locally.");
}


// -------------------------------------------------------
// MVC / API
// -------------------------------------------------------

builder.Services.AddScoped<
    StudentProjectPapers.Filters.MustChangePasswordRedirectFilter>();

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<
        StudentProjectPapers.Filters.MustChangePasswordRedirectFilter>();
});


// -------------------------------------------------------
// Database
// -------------------------------------------------------

builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    options.UseSqlServer(connectionString);
});


// -------------------------------------------------------
// Identity
// -------------------------------------------------------

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;

        options.User.RequireUniqueEmail = true;

        options.Lockout.MaxFailedAccessAttempts =
            LockoutMaxFailedAccessAttempts;

        options.Lockout.DefaultLockoutTimeSpan =
            TimeSpan.FromMinutes(LockoutWindowMinutes);

        options.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();


// -------------------------------------------------------
// Data Protection (keeps logins and anti-forgery tokens valid across restarts)
// -------------------------------------------------------

try
{
    var keysDir = new DirectoryInfo(
        Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys"));
    keysDir.Create();

    builder.Services
        .AddDataProtection()
        .SetApplicationName("StudentProjectPapers")
        .PersistKeysToFileSystem(keysDir);
}
catch (Exception ex)
{
    Console.WriteLine(
        "WARNING: could not use App_Data/keys for Data Protection keys: " +
        ex.Message);
}


// -------------------------------------------------------
// Rate Limiting
// -------------------------------------------------------

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode =
        StatusCodes.Status429TooManyRequests;

    options.AddPolicy("mobileLogin", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                context.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",

            factory: _ =>
                new FixedWindowRateLimiterOptions
                {
                    AutoReplenishment = true,
                    PermitLimit = LoginRateLimitPermit,
                    QueueLimit = 0,
                    Window = TimeSpan.FromMinutes(
                        LoginRateLimitWindowMinutes)
                }));


    options.AddPolicy("mobileContact", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                context.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",

            factory: _ =>
                new FixedWindowRateLimiterOptions
                {
                    AutoReplenishment = true,
                    PermitLimit = ContactRateLimitPermit,
                    QueueLimit = 0,
                    Window = TimeSpan.FromMinutes(
                        ContactRateLimitWindowMinutes)
                }));


    options.AddPolicy("webLogin", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                context.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",

            factory: _ =>
                new FixedWindowRateLimiterOptions
                {
                    AutoReplenishment = true,
                    PermitLimit = 10,
                    QueueLimit = 0,
                    Window = TimeSpan.FromMinutes(5)
                }));
});


// -------------------------------------------------------
// Email
// -------------------------------------------------------

builder.Services.Configure<EmailSettings>(
    builder.Configuration.GetSection("EmailSettings"));

builder.Services.AddTransient<IEmailService, EmailService>();


// -------------------------------------------------------
// Cookies
// -------------------------------------------------------

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;

    options.Cookie.SecurePolicy =
        builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;

    options.Cookie.SameSite = SameSiteMode.Lax;

    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Home/AccessDenied";

    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});


// -------------------------------------------------------
// JWT Authentication
// -------------------------------------------------------

var requireHttpsMetadata =
    !builder.Environment.IsDevelopment();

builder.Services
    .AddAuthentication()
    .AddJwtBearer(
        JwtBearerDefaults.AuthenticationScheme,
        options =>
        {
            options.RequireHttpsMetadata =
                requireHttpsMetadata;

            options.SaveToken = true;

            options.TokenValidationParameters =
                new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,

                    ValidIssuer = jwtIssuer,
                    ValidAudience = jwtAudience,

                    IssuerSigningKey =
                        new SymmetricSecurityKey(
                            Encoding.UTF8.GetBytes(jwtSecret)),

                    ClockSkew = TimeSpan.FromMinutes(1)
                };
        });


// -------------------------------------------------------
// Build Application
// -------------------------------------------------------

var app = builder.Build();


// -------------------------------------------------------
// Seed Identity data
// -------------------------------------------------------

using (var scope = app.Services.CreateScope())
{
    try
    {
        await SeedData.Initialize(scope.ServiceProvider);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(
            ex,
            "An error occurred while seeding the database.");

        throw;
    }
}


// -------------------------------------------------------
// Check old public document directory
// -------------------------------------------------------

var publicDocDir =
    Path.Combine(
        app.Environment.WebRootPath ?? app.Environment.ContentRootPath,
        "uploads",
        "documents");

if (Directory.Exists(publicDocDir))
{
    app.Logger.LogWarning(
        "SECURITY: wwwroot/uploads/documents still exists at {Path}. " +
        "This directory may expose private student documents. " +
        "Migrate the files to private storage and remove this directory.",
        publicDocDir);
}


// -------------------------------------------------------
// Error handling / HTTPS
// -------------------------------------------------------

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}


// -------------------------------------------------------
// Security Headers + CSP
// -------------------------------------------------------

app.Use(async (context, next) =>
{
    var nonce =
        Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

    context.Items["CspNonce"] = nonce;

    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Frame-Options"] =
            "DENY";

        context.Response.Headers["X-Content-Type-Options"] =
            "nosniff";

        context.Response.Headers["Referrer-Policy"] =
            "strict-origin-when-cross-origin";

        context.Response.Headers["Permissions-Policy"] =
            "geolocation=(), microphone=(), camera=()";

        var csp =
            "default-src 'self'; " +
            "base-uri 'self'; " +
            "object-src 'none'; " +
            "frame-ancestors 'none'; " +
            "form-action 'self'; " +

            $"script-src 'self' 'nonce-{nonce}' " +
            "https://code.jquery.com " +
            "https://cdn.jsdelivr.net " +
            "https://cdn.datatables.net " +
            "https://cdnjs.cloudflare.com; " +

            "style-src 'self' 'unsafe-inline' " +
            "https://cdn.jsdelivr.net " +
            "https://cdnjs.cloudflare.com " +
            "https://cdn.datatables.net " +
            "https://fonts.googleapis.com; " +

            "font-src 'self' data: " +
            "https://cdnjs.cloudflare.com " +
            "https://fonts.gstatic.com; " +

            "img-src 'self' data: https:; " +

            "connect-src 'self';";

        context.Response.Headers["Content-Security-Policy"] =
            csp;

        return Task.CompletedTask;
    });

    await next();
});


// -------------------------------------------------------
// Static Files
// -------------------------------------------------------

app.UseWhen(context =>
{
    var path =
        context.Request.Path.Value ?? string.Empty;

    var isPublicFolder =
        path.StartsWith("/css",
            StringComparison.OrdinalIgnoreCase) ||

        path.StartsWith("/js",
            StringComparison.OrdinalIgnoreCase) ||

        path.StartsWith("/image",
            StringComparison.OrdinalIgnoreCase) ||

        path.StartsWith("/lib",
            StringComparison.OrdinalIgnoreCase) ||

        path.StartsWith("/favicon",
            StringComparison.OrdinalIgnoreCase) ||

        path.StartsWith("/profile-pictures",
            StringComparison.OrdinalIgnoreCase);

    var isPrivatePath =
        path.StartsWith("/uploads",
            StringComparison.OrdinalIgnoreCase) ||

        path.StartsWith("/private-uploads",
            StringComparison.OrdinalIgnoreCase);

    return isPublicFolder && !isPrivatePath;
},
subApp =>
{
    subApp.UseStaticFiles();
});


// -------------------------------------------------------
// Middleware
// -------------------------------------------------------

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();

app.UseAuthorization();


// -------------------------------------------------------
// Routes
// -------------------------------------------------------

app.MapControllers();

app.MapControllerRoute(
    name: "default",
    pattern:
        "{controller=Home}/{action=Index}/{id?}");


// -------------------------------------------------------

app.Run();