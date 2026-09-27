using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RestroSync.Services;

/// <summary>The parts of a Cloudinary upload response RestroSync keeps.</summary>
public sealed record CloudinaryUpload(string SecureUrl, string PublicId);

/// <summary>
/// Small Cloudinary client used for profile pictures and menu (dish) photos. The upload is SIGNED
/// on the server (sha1 of the parameters + the API secret), so the secret never reaches the
/// browser — the page only posts the image itself. Cloudinary stores the file and returns an HTTPS
/// url; the picture is cropped and re-encoded on their side, which also means a user cannot smuggle
/// a non-image file through the upload.
///
/// Every upload also returns the asset's public id: that is what lets a later upload REPLACE the
/// old photo (destroy it once the row no longer points at it) so storage never accumulates
/// orphans.
///
/// Configure in appsettings.json:
///   "Cloudinary": { "CloudName": "…", "ApiKey": "…", "ApiSecret": "…",
///                    "ProfileFolder": "restrosync/profiles", "MenuFolder": "restrosync/menu",
///                    "LogoFolder": "restrosync/logos" }
/// </summary>
public sealed class CloudinaryService
{
    /// <summary>Square, face-centred crop that any avatar slot can render unchanged.</summary>
    private const string ProfileTransformation = "c_fill,g_face,w_400,h_400,q_auto,f_auto";

    /// <summary>4:3 landscape crop for the dish cards on the till and the manager's menu list.</summary>
    private const string MenuTransformation = "c_fill,w_800,h_600,q_auto,f_auto";

    /// <summary>
    /// Fit, never crop: a logo is usually a wordmark, and cutting one in half to force a square is
    /// worse than the empty space around it. The sidebar renders it inside a rounded box anyway.
    /// </summary>
    private const string LogoTransformation = "c_fit,w_400,h_400,q_auto,f_auto";

    private readonly HttpClient _http;
    private readonly ILogger<CloudinaryService> _logger;
    private readonly string _cloudName;
    private readonly string _apiKey;
    private readonly string _apiSecret;
    private readonly string _profileFolder;
    private readonly string _menuFolder;
    private readonly string _logoFolder;

    public CloudinaryService(HttpClient http, IConfiguration configuration, ILogger<CloudinaryService> logger)
    {
        _http = http;
        _logger = logger;
        _cloudName = (configuration["Cloudinary:CloudName"] ?? string.Empty).Trim();
        _apiKey = (configuration["Cloudinary:ApiKey"] ?? string.Empty).Trim();
        _apiSecret = (configuration["Cloudinary:ApiSecret"] ?? string.Empty).Trim();
        _profileFolder = (configuration["Cloudinary:ProfileFolder"] ?? "restrosync/profiles").Trim();
        _menuFolder = (configuration["Cloudinary:MenuFolder"] ?? "restrosync/menu").Trim();
        _logoFolder = (configuration["Cloudinary:LogoFolder"] ?? "restrosync/logos").Trim();
    }

    /// <summary>True when all three credentials are present; the page explains itself when false.</summary>
    public bool IsConfigured => _cloudName.Length > 0 && _apiKey.Length > 0 && _apiSecret.Length > 0;

    /// <summary>
    /// Uploads one user's profile picture into its own folder and returns the HTTPS url plus the
    /// public id (kept so a later upload can replace, and dispose of, the previous asset).
    /// Throws <see cref="InvalidOperationException"/> when Cloudinary refuses the file — callers
    /// turn that into a friendly message.
    /// </summary>
    public async Task<CloudinaryUpload> UploadProfilePictureAsync(
        Stream content, string fileName, string? contentType, int userId, CancellationToken cancellationToken = default)
        => await UploadAsync(content, fileName, contentType, $"{_profileFolder}/{userId}", ProfileTransformation, cancellationToken);

    /// <summary>
    /// Uploads a dish photo for one branch. Same signed server-side upload as the avatars, but with a
    /// 4:3 landscape crop so the till's menu cards and the manager's list share one shape.
    /// </summary>
    public async Task<CloudinaryUpload> UploadMenuImageAsync(
        Stream content, string fileName, string? contentType, int restaurantId, CancellationToken cancellationToken = default)
        => await UploadAsync(content, fileName, contentType, $"{_menuFolder}/{restaurantId}", MenuTransformation, cancellationToken);

    /// <summary>
    /// Uploads a branch's sidebar logo. Same signed server-side upload as the aliases above, but the
    /// asset keeps its own shape (<c>c_fit</c>) so a wordmark is never cropped.
    /// </summary>
    public async Task<CloudinaryUpload> UploadRestaurantLogoAsync(
        Stream content, string fileName, string? contentType, int restaurantId, CancellationToken cancellationToken = default)
        => await UploadAsync(content, fileName, contentType, $"{_logoFolder}/{restaurantId}", LogoTransformation, cancellationToken);

    /// <summary>
    /// The shared upload path: signs the request (every field except file, api_key and signature must be
    /// signed), posts the file, and returns the delivery url with the transformation already applied
    /// plus the public id kept so a later upload can replace and dispose of this asset.
    /// Throws <see cref="InvalidOperationException"/> when Cloudinary refuses the file — callers turn
    /// that into a friendly message.
    /// </summary>
    private async Task<CloudinaryUpload> UploadAsync(
        Stream content, string fileName, string? contentType, string folder, string transformation,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Cloudinary is not configured.");
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        var signature = Sign($"folder={folder}&timestamp={timestamp}&transformation={transformation}");

        using var form = new MultipartFormDataContent();

        var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);

        form.Add(file, "file", string.IsNullOrWhiteSpace(fileName) ? "image" : fileName);
        form.Add(new StringContent(_apiKey), "api_key");
        form.Add(new StringContent(timestamp), "timestamp");
        form.Add(new StringContent(folder), "folder");
        form.Add(new StringContent(transformation), "transformation");
        form.Add(new StringContent(signature), "signature");

        using var response = await _http.PostAsync(Endpoint("image/upload"), form, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Cloudinary upload failed with {Status}: {Payload}", (int)response.StatusCode, payload);
            throw new InvalidOperationException(
                ReadErrorMessage(payload) ?? $"Cloudinary rejected the image (HTTP {(int)response.StatusCode}).");
        }

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        var url = root.TryGetProperty("secure_url", out var urlElement) ? urlElement.GetString() : null;
        var publicId = root.TryGetProperty("public_id", out var idElement) ? idElement.GetString() : null;

        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(publicId))
        {
            throw new InvalidOperationException("Cloudinary returned an unexpected response.");
        }

        // Cloudinary echoes the ORIGINAL asset in secure_url even when a transformation is signed
        // with the upload, so the delivery url is built here: every <img> then downloads a
        // pre-cropped, auto-format image instead of the full-size photo the browser just sent us.
        return new CloudinaryUpload(WithTransformation(url, transformation), publicId);
    }

    /// <summary>Inserts an upload transformation into a Cloudinary delivery url.</summary>
    private static string WithTransformation(string secureUrl, string transformation)
    {
        const string marker = "/image/upload/";
        var index = secureUrl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);

        return index < 0
            ? secureUrl
            : secureUrl.Insert(index + marker.Length, $"{transformation}/");
    }

    /// <summary>Deletes a previously uploaded picture. Best effort: a failure only gets logged.</summary>
    public async Task DeleteAsync(string publicId, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(publicId))
        {
            return;
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var signature = Sign($"public_id={publicId}&timestamp={timestamp}");

        using var form = new MultipartFormDataContent
        {
            { new StringContent(_apiKey), "api_key" },
            { new StringContent(publicId), "public_id" },
            { new StringContent(timestamp), "timestamp" },
            { new StringContent(signature), "signature" }
        };

        using var response = await _http.PostAsync(Endpoint("image/destroy"), form, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Cloudinary delete of {PublicId} failed with {Status}.", publicId, (int)response.StatusCode);
        }
    }

    private string Endpoint(string action) => $"https://api.cloudinary.com/v1_1/{_cloudName}/{action}";

    /// <summary>sha1(parameters + api_secret) as lower-case hex — Cloudinary's signature scheme.</summary>
    private string Sign(string parameters) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(parameters + _apiSecret))).ToLowerInvariant();

    private static string? ReadErrorMessage(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.TryGetProperty("error", out var error)
                   && error.TryGetProperty("message", out var message)
                ? message.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
