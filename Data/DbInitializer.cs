using Microsoft.AspNetCore.Identity;
using RestroSync.Models;

namespace RestroSync.Data;

/// <summary>
/// Seeds the default Admin role and the initial admin account.
/// </summary>
public static class DbInitializer
{
    public const string AdminRole = "Admin";

    // Default admin credentials — change the password after first login!
    public const string DefaultAdminEmail = "dens@restrosync.com";
    public const string DefaultAdminPassword = "admin123";

    // Previous seed account removed so exactly one admin exists.
    private const string LegacyAdminEmail = "admin@restrosync.com";

    public static async Task InitializeAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        // Ensure the Admin role exists.
        if (!await roleManager.RoleExistsAsync(AdminRole))
        {
            await roleManager.CreateAsync(new IdentityRole(AdminRole));
        }

        // Remove the legacy seed account so there is exactly one admin.
        var legacy = await userManager.FindByEmailAsync(LegacyAdminEmail);
        if (legacy is not null)
        {
            await userManager.DeleteAsync(legacy);
        }

        // Seed the default admin account (only if it doesn't already exist).
        var admin = await userManager.FindByEmailAsync(DefaultAdminEmail);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                UserName = DefaultAdminEmail,
                Email = DefaultAdminEmail,
                EmailConfirmed = true,
                FullName = "Restaurant Admin",
                IsActive = true
            };

            var result = await userManager.CreateAsync(admin, DefaultAdminPassword);
            if (result.Succeeded)
            {
                await userManager.AddToRoleAsync(admin, AdminRole);
            }
        }
    }
}
