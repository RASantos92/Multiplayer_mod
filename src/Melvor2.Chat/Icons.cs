using Godot;

namespace Melvor2.Chat;

/// <summary>Icons drawn by the mod itself (the game has no chat icon to borrow).</summary>
internal static class Icons
{
    // Same warm paper colour the game uses for header button labels.
    private const string Paper = "#E2DBCD";

    private const string ChatSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
          <path fill="#E2DBCD" d="M12 8h40a8 8 0 0 1 8 8v24a8 8 0 0 1-8 8H30L16 60V48h-4a8 8 0 0 1-8-8V16a8 8 0 0 1 8-8z"/>
          <rect x="16" y="19" width="32" height="5" rx="2.5" fill="#2B2A27"/>
          <rect x="16" y="31" width="22" height="5" rx="2.5" fill="#2B2A27"/>
        </svg>
        """;

    private const string SkullSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
          <g fill="#E2DBCD">
            <rect x="4" y="40" width="56" height="7" rx="3.5" transform="rotate(28 32 43.5)"/>
            <rect x="4" y="40" width="56" height="7" rx="3.5" transform="rotate(-28 32 43.5)"/>
            <circle cx="32" cy="24" r="17"/>
            <rect x="22" y="34" width="20" height="12" rx="3"/>
          </g>
          <circle cx="25" cy="24" r="5" fill="#2B2A27"/>
          <circle cx="39" cy="24" r="5" fill="#2B2A27"/>
          <rect x="30" y="30" width="4" height="6" rx="2" fill="#2B2A27"/>
          <rect x="27" y="40" width="2" height="6" fill="#2B2A27"/>
          <rect x="31" y="40" width="2" height="6" fill="#2B2A27"/>
          <rect x="35" y="40" width="2" height="6" fill="#2B2A27"/>
        </svg>
        """;

    private static Texture2D? s_chat;
    private static Texture2D? s_skull;

    /// <summary>Skull and crossbones, for a raid fighter who has fallen or left.</summary>
    public static Texture2D Skull => s_skull ??= FromSvg(SkullSvg);

    public static Texture2D Chat => s_chat ??= FromSvg(ChatSvg);

    private static readonly Dictionary<string, Texture2D?> s_skills = new();

    /// <summary>
    /// The game's icon for a skill, looked up by its display name ("Fishing" → res://Assets/Icons/Fishing.png).
    /// Returns null when there is no match, for example if the other player's game is not in English.
    /// </summary>
    public static Texture2D? Skill(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (s_skills.TryGetValue(name, out Texture2D? cached)) return cached;

        // Names come from other players via the server, so only plain letters and digits reach a file path.
        string file = new string(name.Where(char.IsAsciiLetterOrDigit).ToArray());
        Texture2D? texture = file.Length == 0 ? null : Game("res://Assets/Icons/" + file + ".png");
        s_skills[name] = texture;
        return texture;
    }

    /// <summary>A texture shipped with the game, or null if the game no longer has it.</summary>
    public static Texture2D? Game(string path) =>
        ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;

    private static readonly Dictionary<string, Texture2D?> s_art = new();

    /// <summary>
    /// A picture shipped inside the mod's DLL (a PNG in the project's Assets folder), or null when the mod was
    /// built without it or it cannot be read. Callers draw a plain shape instead.
    /// </summary>
    public static Texture2D? Art(string fileName)
    {
        if (s_art.TryGetValue(fileName, out Texture2D? known)) return known;
        Texture2D? made = null;
        try
        {
            System.Reflection.Assembly mod = typeof(Icons).Assembly;
            string? name = mod.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));
            using Stream? stream = name == null ? null : mod.GetManifestResourceStream(name);
            if (stream != null)
            {
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                var image = new Image();
                if (image.LoadPngFromBuffer(bytes.ToArray()) == Error.Ok)
                {
                    image.GenerateMipmaps(); // Shown much smaller than it is drawn.
                    made = ImageTexture.CreateFromImage(image);
                }
            }
        }
        catch (Exception e)
        {
            ModEntry.Log("Mod picture " + fileName + " not available: " + e.Message);
        }
        s_art[fileName] = made;
        return made;
    }

    private static Texture2D FromSvg(string svg)
    {
        var image = new Image();
        Error error = image.LoadSvgFromString(svg.Replace("#E2DBCD", Paper), 1.0f);
        if (error != Error.Ok) throw new InvalidOperationException("Could not render mod icon: " + error);
        return ImageTexture.CreateFromImage(image);
    }
}
