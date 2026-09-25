namespace RestroSync.Services;

/// <summary>
/// Builds the absolute base URL for links we hand OUT of the app — currently the Stripe
/// Checkout success/cancel pages, which Stripe needs as full URLs.
///
/// <c>App:PublicBaseUrl</c> pins those links to the real public origin
/// (https://restrosync.runasp.net) so they stay on HTTPS regardless of how the request
/// reached the server. Leave the setting empty to fall back to the current request's
/// scheme + host, which is what you want when testing Stripe locally.
/// </summary>
public static class PublicUrl
{
    public static string BaseUrl(HttpRequest request, IConfiguration config)
    {
        var configured = config["App:PublicBaseUrl"];

        return string.IsNullOrWhiteSpace(configured)
            ? $"{request.Scheme}://{request.Host.Value}"
            : configured.TrimEnd('/');
    }
}
