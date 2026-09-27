using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// The sidebar brand for a branch: its own logo and name when it has them, the RestroSync defaults
/// when it does not.
///
/// Shared by every area sidebar and by the branding form on the profile page, so the fallback rules
/// live in exactly one place — a branch that clears its logo must go back to the default everywhere
/// at once. The logo url is resolved by the caller with <c>Url.Content</c> because "~/" only means
/// anything to the view engine.
/// </summary>
public static class Branding
{
    /// <summary>The app's own logo, used until a branch uploads one (and again after it removes it).</summary>
    public const string DefaultLogoPath = "~/images/logo.png";

    /// <summary>Shown in the sidebar while a branch has no name of its own.</summary>
    public const string DefaultName = "RestroSync";

    public static string LogoUrl(Restaurant? branch, string defaultLogoUrl) =>
        string.IsNullOrWhiteSpace(branch?.LogoUrl) ? defaultLogoUrl : branch!.LogoUrl!;

    public static string Name(Restaurant? branch) =>
        string.IsNullOrWhiteSpace(branch?.RestaurantName) ? DefaultName : branch!.RestaurantName;
}
