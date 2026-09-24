using Microsoft.AspNetCore.Authentication;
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

// Cloudinary (profile pictures). The upload is signed on the SERVER, so the API secret never
// reaches the browser — the page only posts the chosen image.
builder.Services.AddHttpClient<RestroSync.Services.CloudinaryService>();

// Membership-driven roles (ERD): roles are derived from organization_members /
// restaurant_members on every request instead of stored ASP.NET Identity roles.
builder.Services.AddScoped<IClaimsTransformation, MembershipClaimsTransformer>();

// Connect to MySQL (Laragon). AutoDetect supports both MySQL and MariaDB.
builder.Services.AddDbContext<AppDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    options.UseMySql(connectionString, ServerVersion.AutoDetect(connectionString));
});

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
    options.LoginPath = "/RestroSync/Login";
    options.LogoutPath = "/RestroSync/Logout";
    options.AccessDeniedPath = "/RestroSync/Login";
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
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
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

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// Public marketing landing lives at /RestroSync (the bare root / redirects to it, and the
// shared login stays at /RestroSync/Login). This exact single-segment route is registered
// before the area routes so /RestroSync resolves to Home/Index, while /RestroSync/Login and
// /RestroSync/{area}/... still need more segments and are unaffected.
app.MapControllerRoute(
    name: "landing",
    pattern: "RestroSync",
    defaults: new { controller = "Home", action = "Index" })
    .WithStaticAssets();

app.MapControllerRoute(
    name: "areas",
    pattern: "RestroSync/{area:exists}/{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

// Maps attribute-routed controllers (e.g. the Stripe webhook at /api/webhooks/stripe).
app.MapControllers();


app.Run();
