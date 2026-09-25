namespace RestroSync.Services;

/// <summary>
/// Resolves the picture shown for a menu item.
///
/// A dish without an uploaded photo falls back to ONE shared placeholder file rather than a broken
/// <c>&lt;img&gt;</c>, so the till's menu cards, the manager's list and any future surface all show
/// the same thing when an item has no photo yet — and removing a photo simply drops back to it.
/// </summary>
public static class MenuImages
{
    /// <summary>Shared default for every dish that has no photo of its own.</summary>
    public const string Placeholder = "/images/menu-placeholder.svg";

    public static string For(string? url) => string.IsNullOrWhiteSpace(url) ? Placeholder : url;
}
