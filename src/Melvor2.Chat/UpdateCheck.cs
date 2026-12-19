using System.Text.Json;

namespace Melvor2.Chat;

/// <summary>
/// Finds out whether a newer version of the mod has been published, by asking GitHub for the tag of the
/// repository's latest release (the same release the install line downloads). Asked once after guilds are
/// enabled and then every few hours; nothing about the player is sent.
/// </summary>
internal static class UpdateCheck
{
    private const string Url = "https://api.github.com/repos/RASantos92/Multiplayer_mod/releases/latest";
    private const double RecheckSeconds = 3 * 60 * 60;
    private const double RetrySeconds = 10 * 60;

    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static double s_wait;
    private static bool s_asking;
    private static volatile string? s_found;
    private static string s_latest = "";

    /// <summary>The newer version that is out, such as "0.13.1", or null when this one is the latest (or unknown).</summary>
    public static string? Newer { get; private set; }

    /// <summary>Raised on the main thread when <see cref="Newer"/> changes.</summary>
    public static event Action? Changed;

    /// <summary>Call every frame on the main thread while guilds are enabled.</summary>
    public static void Tick(double delta)
    {
        string? found = s_found;
        if (found != null)
        {
            s_found = null;
            if (found != s_latest)
            {
                s_latest = found;
                Newer = IsNewer(found, ModEntry.Version) ? found : null;
                Changed?.Invoke();
            }
        }

        s_wait -= delta;
        if (s_wait > 0 || s_asking) return;
        s_asking = true;
        s_wait = RetrySeconds;
        _ = Task.Run(async () =>
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Url);
                request.Headers.TryAddWithoutValidation("User-Agent", "Melvor2Chat-update-check");
                request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                using HttpResponseMessage response = await s_http.SendAsync(request).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (doc.RootElement.TryGetProperty("tag_name", out JsonElement tag) && tag.ValueKind == JsonValueKind.String)
                    {
                        s_found = (tag.GetString() ?? "").TrimStart('v', 'V').Trim();
                        s_wait = RecheckSeconds;
                    }
                }
            }
            catch (Exception)
            {
                // Offline, or GitHub is busy: ask again later.
            }
            s_asking = false;
        });
    }

    /// <summary>True when version text `a` ("0.13.1") is higher than `b`. Anything unreadable is not newer.</summary>
    internal static bool IsNewer(string a, string b) =>
        Version.TryParse(a, out Version? x) && Version.TryParse(b, out Version? y) && x > y;
}
