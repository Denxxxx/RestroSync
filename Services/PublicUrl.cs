namespace RestroSync.Services;

/// <summary>
/// Builds the absolute base URL for links we hand OUT of the app — the Stripe Checkout
/// success/cancel pages, which Stripe needs as full URLs.
///
/// It is derived from the incoming request on purpose. The browser reached us on a specific
/// scheme and host, and that is exactly where it has to come back to. Do NOT make this
/// configurable: a pinned https URL sent buyers to a host with no working HTTPS binding
/// (ERR_CONNECTION_RESET) after a successful payment, and left paying customers unactivated.
/// Once HTTPS is enabled the request scheme becomes https on its own and this follows.
/// </summary>
public static class PublicUrl
{
    public static string BaseUrl(HttpRequest request) => $"{request.Scheme}://{request.Host.Value}";
}
