using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace RestroSync.Services;

/// <summary>
/// Google reCAPTCHA v2 ("I'm not a robot") settings, bound from the "Recaptcha" section of
/// appsettings.json. Paste the keys from https://www.google.com/recaptcha/admin there:
/// SiteKey is public (rendered into the login page), SecretKey is private (server only).
/// </summary>
public class RecaptchaOptions
{
    /// <summary>Public site key — safe to expose in the page markup.</summary>
    public string SiteKey { get; set; } = string.Empty;

    /// <summary>Private secret key — used only by the server when verifying a token.</summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    /// The widget is only rendered (and the token only checked) once BOTH keys are filled in,
    /// so the login page keeps working before the keys are added.
    /// </summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(SecretKey);
}

/// <summary>
/// Verifies the token posted by the reCAPTCHA widget against Google's siteverify API.
/// When the keys are not configured the check is skipped (the feature is simply off).
/// </summary>
public class RecaptchaService
{
    private const string VerifyUrl = "https://www.google.com/recaptcha/api/siteverify";

    private readonly HttpClient _http;
    private readonly ILogger<RecaptchaService> _logger;

    public RecaptchaService(
        HttpClient http,
        IOptions<RecaptchaOptions> options,
        ILogger<RecaptchaService> logger)
    {
        _http = http;
        Config = options.Value;
        _logger = logger;
    }

    public RecaptchaOptions Config { get; }

    public bool IsConfigured => Config.IsConfigured;

    /// <summary>
    /// True when the token is valid. Returns true (fail open) only when the captcha is not
    /// configured or when Google cannot be reached — a captcha must never lock out every user.
    /// </summary>
    public async Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var form = new Dictionary<string, string>
        {
            ["secret"] = Config.SecretKey,
            ["response"] = token
        };

        if (!string.IsNullOrWhiteSpace(remoteIp))
        {
            form["remoteip"] = remoteIp;
        }

        try
        {
            using var response = await _http.PostAsync(VerifyUrl, new FormUrlEncodedContent(form), ct);
            var result = await response.Content.ReadFromJsonAsync<RecaptchaResponse>(ct);

            if (result?.Success == true)
            {
                return true;
            }

            // A wrong/expired key is a CONFIGURATION problem, not a failed challenge: Google
            // says so through error-codes. Blocking on it would lock every user out of the
            // product (nobody could ever pass the widget), so fail open and shout in the log.
            if (result?.ErrorCodes?.Any(code => ConfigurationErrorCodes.Contains(code)) == true)
            {
                _logger.LogWarning(
                    "reCAPTCHA rejected the SECRET key ({Codes}). Check the Recaptcha:SiteKey / Recaptcha:SecretKey values in appsettings.json. Allowing the sign-in attempt.",
                    string.Join(", ", result.ErrorCodes));
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            // A network hiccup must never lock everyone out of the product.
            _logger.LogWarning(ex, "reCAPTCHA verification could not be completed; allowing the sign-in attempt.");
            return true;
        }
    }

    /// <summary>Google error-codes that mean "your keys are wrong" rather than "the user failed the challenge".</summary>
    private static readonly HashSet<string> ConfigurationErrorCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "missing-input-secret",
        "invalid-input-secret",
        "invalid-keys",
        "bad-request"
    };

    private sealed class RecaptchaResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("error-codes")]
        public string[]? ErrorCodes { get; set; }
    }
}
