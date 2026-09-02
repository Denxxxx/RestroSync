using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RestroSync.Data;
using RestroSync.Models;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();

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
// ManageUsersController instead).
builder.Services.RemoveAll<IUserValidator<ApplicationUser>>();
builder.Services.AddScoped<IUserValidator<ApplicationUser>, AppUserValidator>();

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
    await DbInitializer.InitializeAsync(scope.ServiceProvider);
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

app.MapControllerRoute(
    name: "areas",
    pattern: "RestroSync/{area:exists}/{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
