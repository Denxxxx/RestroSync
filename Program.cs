using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuestPDF.Infrastructure;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Services;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

// QuestPDF renders the manager's sales report. The Community licence is free for
// organisations below the revenue threshold (see questpdf.com/license).
QuestPDF.Settings.License = LicenseType.Community;

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();

// SaaS helpers: tenant (organisation/branch) resolution + Stripe billing.
builder.Services.AddScoped<RestroSync.Services.TenantService>();
builder.Services.AddScoped<RestroSync.Services.StripeService>();
builder.Services.AddScoped<RestroSync.Services.BillingTracker>();
builder.Services.AddScoped<RestroSync.Services.ReportPdfService>();
// Goods receipts (the supplier transaction record) are rendered as A4 PDFs too.
builder.Services.AddScoped<RestroSync.Services.GoodsReceiptPdfService>();

// Inventory stock engine: transactional receiving (auto batch creation), FEFO order
// consumption with per-batch costing, wastage/adjustments and supplier returns.
builder.Services.AddScoped<RestroSync.Services.InventoryStockService>();

// CRM: the single place a customer is matched or created (organisation-scoped).
builder.Services.AddScoped<RestroSync.Services.CustomerDirectory>();

// Loyalty: the guest's points ledger — earned on a settled bill, redeemed at the till.
builder.Services.AddScoped<RestroSync.Services.LoyaltyService>();

// Cloudinary (profile pictures). The upload is signed on the SERVER, so the API secret never
// reaches the browser — the page only posts the chosen image.
builder.Services.AddHttpClient<RestroSync.Services.CloudinaryService>();

// Transactional email. TWO transports, picked by Program.cs: SMTP is preferred whenever it has
// credentials because it needs no domain of your own (a Gmail app password is enough to send real
// mail to real people); Mailgun is the alternative once a DNS-verified domain exists. While neither
// is configured nothing is sent and the log says so, so the app still runs on a machine where email
// has not been set up yet.
builder.Services.Configure<RestroSync.Services.SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.AddScoped<RestroSync.Services.SmtpEmailService>();

builder.Services.Configure<RestroSync.Services.MailgunOptions>(builder.Configuration.GetSection("Mailgun"));
builder.Services.AddHttpClient<RestroSync.Services.MailgunEmailService>();

// One transport for the whole app, chosen per request from the configuration.
builder.Services.AddScoped<RestroSync.Services.IEmailService>(sp =>
{
    var smtp = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RestroSync.Services.SmtpOptions>>().Value;
    return smtp.IsConfigured
        ? sp.GetRequiredService<RestroSync.Services.SmtpEmailService>()
        : sp.GetRequiredService<RestroSync.Services.MailgunEmailService>();
});

// The two things we email: account links (confirm address / reset password) and payment receipts.
builder.Services.AddScoped<RestroSync.Services.AccountMailer>();
builder.Services.AddScoped<RestroSync.Services.BillingMailer>();

// Six-digit sign-up / password-reset codes: issued, checked and consumed server-side.
builder.Services.AddScoped<RestroSync.Services.EmailCodeService>();

// Google reCAPTCHA on the login form. Keys live in appsettings.json "Recaptcha" — while the
// keys are empty the widget is hidden and the check is skipped, so nothing breaks.
builder.Services.Configure<RestroSync.Services.RecaptchaOptions>(
    builder.Configuration.GetSection("Recaptcha"));
builder.Services.AddHttpClient<RestroSync.Services.RecaptchaService>();

// Membership-driven roles (ERD): roles are derived from organization_members /
// restaurant_members on every request instead of stored ASP.NET Identity roles.
builder.Services.AddScoped<IClaimsTransformation, MembershipClaimsTransformer>();

// Connect to MySQL (Laragon). AutoDetect supports both MySQL and MariaDB.
builder.Services.AddDbContext<AppDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    options.UseMySql(connectionString, ServerVersion.AutoDetect(connectionString));
});

// Identity's email-confirmation and password-reset tokens are protected with the DataProtection
// key ring. By default that ring lives outside the site (under the account profile), which is not
// guaranteed to survive a recycle or a redeploy on shared hosting — and a wiped ring silently
// invalidates every link already emailed out (and signs everyone out). Keep it inside the app.
// NOTE: App_Data must survive a deploy; if it is ever cleared, just send the link again.
try
{
    var keysFolder = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
    Directory.CreateDirectory(keysFolder);
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keysFolder))
        .SetApplicationName("RestroSync");
}
catch (Exception ex)
{
    // Not fatal: the app falls back to the default (in-memory/profile) key ring, and emailed
    // links then stop working after a restart — worth a loud warning, not a failed startup.
    Console.WriteLine($"WARNING: could not persist the DataProtection key ring: {ex.Message}");
}

// ASP.NET Core Identity — secure authentication with EF Core storage.
builder.Services.AddIdentity<ApplicationUser, IdentityRole<int>>(options =>
{
    // Password policy (security) — relaxed to allow the requested admin password
    // (e.g. "admin123") while keeping a baseline of length + digit + lowercase.
    options.Password.RequiredLength = 8;
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;

    // Lockout policy — mitigates brute-force attacks.
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);

    // Email uniqueness is enforced in the controllers (Create/Edit) via a direct
    // query on Email. Identity's built-in check queries the removed NormalizedEmail
    // column, so it is disabled here.
    options.User.RequireUniqueEmail = false;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// Identity's default user validator queries the removed NormalizedUserName/
// NormalizedEmail columns via FindByNameAsync/FindByEmailAsync. Replace it with a
// validator that skips those DB lookups (email uniqueness is enforced in the
// controllers instead).
builder.Services.RemoveAll<IUserValidator<ApplicationUser>>();
builder.Services.AddScoped<IUserValidator<ApplicationUser>, AppUserValidator>();

// The default claims factory reads user claims + Identity roles on every sign-in.
// RestroSync has no Identity roles/claims (roles come from memberships), so replace
// it with a minimal factory (id/email/stamp claims only).
builder.Services.RemoveAll<IUserClaimsPrincipalFactory<ApplicationUser>>();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, RestroSync.Services.TenantUserClaimsPrincipalFactory>();

// Authentication cookie behavior.
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Login";
    options.LogoutPath = "/Logout";
    options.AccessDeniedPath = "/Login";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;

    // Revoke deactivated accounts immediately — even if they are already signed in.
    // This runs on every authenticated request, so a user whose account is deactivated
    // is signed out on their very next request and sees a message on the login page.
    options.Events.OnValidatePrincipal = async context =>
    {
        try
        {
            // 1) Keep the standard security-stamp validation (revokes sessions when the
            //    stamp changes, e.g. after a password reset or deactivation).
            await SecurityStampValidator.ValidatePrincipalAsync(context);
        }
        catch (Exception)
        {
            // A cookie that no longer maps to a user (e.g. a leftover from before the
            // key type changed, or a deleted account) must never 500 — just log out.
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        // 2) Also reject + sign out users whose accounts were deactivated.
        if (context.Principal?.Identity?.IsAuthenticated == true)
        {
            var userManager = context.HttpContext.RequestServices
                .GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.GetUserAsync(context.Principal);

            if (user is null || !user.IsActive)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);

                // Short-lived flag so the login page can show "account deactivated".
                context.HttpContext.Response.Cookies.Append(
                    "RestroSync.AccountStatus", "deactivated",
                    new CookieOptions
                    {
                        HttpOnly = true,
                        SameSite = SameSiteMode.Lax,
                        IsEssential = true,
                        Secure = context.HttpContext.Request.IsHttps,
                        Expires = DateTimeOffset.UtcNow.AddMinutes(5)
                    });
            }
        }
    };
});

var app = builder.Build();

// Apply pending migrations and seed the default admin account.
//
// There is no `dotnet ef database update` step in the GitHub workflow on purpose: the MonsterASP
// MySQL server is only reachable from the web host, so a runner cannot migrate it. Instead the
// migrations travel INSIDE this build and are applied right here at startup, before the app serves
// its first request — that is what makes a push to main update the production schema by itself.
// The log line below is the deploy's proof that it happened.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    var pendingMigrations = (await db.Database.GetPendingMigrationsAsync()).ToList();
    await db.Database.MigrateAsync();

    if (pendingMigrations.Count == 0)
    {
        app.Logger.LogInformation("Database schema is up to date — no pending migrations.");
    }
    else
    {
        app.Logger.LogInformation(
            "Applied {Count} pending database migration(s): {Migrations}",
            pendingMigrations.Count, string.Join(", ", pendingMigrations));
    }

    await DbInitializer.InitializeAsync(
        scope.ServiceProvider,
        seedDemoTenant: app.Configuration.GetValue("Demo:SeedDemoTenant", false));
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

// Friendly pages for HTTP errors that are NOT exceptions: a mistyped URL (404), a
// disallowed method (405), a rejected request (400) and so on. The request is re-run
// through HomeController.StatusCode, which keeps the ORIGINAL status code but renders a
// page the visitor can read. /api is excluded so the Stripe webhook keeps answering with
// a bare status and no HTML body.
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/Home/StatusCode", "?code={0}"));

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// Everything is served from the site root: the marketing landing is / and the staff areas are
// /Admin/..., /Manager/... . The auth pages (/Login, /Logout) are ATTRIBUTE-routed on
// RestroSyncController, because that controller is NAMED "RestroSync" and the conventional
// default route below would otherwise expose them a second time at /RestroSync/Login.
app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

// Maps attribute-routed controllers (e.g. the Stripe webhook at /api/webhooks/stripe).
app.MapControllers();


app.Run();
