using System.Text.Json;
using Godot;

namespace Melvor2.Chat.Guilds;

/// <summary>One part of the mod that can be switched off: what the player sees on "My features".</summary>
internal sealed record Feature(string Id, string Name, string Hint);

/// <summary>One piece of a feature a guild owner can switch on its own, such as a Guild Grounds location.</summary>
internal sealed record FeaturePart(string Id, string Name, string Group);

/// <summary>A feature as the guild server lists it for owners, with the pieces that have their own switch.</summary>
internal sealed record GuildFeature(string Id, string Name, string Text, string PartsName, List<FeaturePart> Parts);

/// <summary>
/// The parts of the mod that are optional. Each can be switched off twice over: by a guild's owner for the
/// whole guild (kept by the guild server, see GuildService.GuildAllows) and by a player for themself (kept on
/// this PC, see <see cref="FeatureSettings"/>). A feature runs for me in a guild only when both allow it:
/// GuildService.FeatureOn.
///
/// To add a feature: add an entry to All (and to the server's features.js), and check FeatureOn or
/// AnyFeatureOn where the feature does its work. Both settings pages list it without further changes.
/// </summary>
internal static class Features
{
    public const string Grounds = "grounds";
    public const string Market = "market";
    public const string Storage = "storage";
    public const string PartyXp = "partyXp";
    public const string PartyCombat = "partyCombat";
    public const string Raids = "raids";

    /// <summary>Only on "My features": notifications are each player's own business, not the guild's.</summary>
    public const string Notices = "notices";
    public const string ChatNotices = "chatNotices";
    public const string Looks = "looks";

    public static readonly IReadOnlyList<Feature> All = new[]
    {
        new Feature(Grounds, "Guild Grounds",
            "Off: the Guild Grounds tab is hidden, what you do is no longer counted towards any guild's tasks, and "
            + "you do not get the guilds' passive bonuses."),
        new Feature(Market, "Marketplace",
            "Off: the Marketplace tab and the bank's \"Sell on guild market\" button are hidden. Anything already "
            + "on its way to you (returned items, gold from a sale) still arrives, and listings you made stay up "
            + "until you switch this back on and take them down."),
        new Feature(Storage, "Shared Storage",
            "Off: the Storage tab is hidden. Anything you took out that is still on its way to you arrives, and "
            + "what you put in stays with the guild."),
        new Feature(PartyXp, "Train together",
            "Off: you do not get bonus XP when a guild mate does the same action as you. They still get theirs."),
        new Feature(PartyCombat, "Fight together",
            "Off: guild mates fighting the same enemy do not add damage to your fight. Yours still counts in theirs."),
        new Feature(Raids, "Guild Raids",
            "Off: the Raids tab is hidden, you get no Raid Requests, the bonus on your equipped Raid Stone stops, and "
            + "the Guild Tablet's bonuses no longer count for you. Your stones stay yours, and raid rewards already "
            + "earned still arrive."),
        new Feature(Notices, "Guild notifications",
            "Off: no \"Guild News\" window when you load your save, no notification when a guild mate joins or leaves what you "
            + "are doing, no Raid Requests or raid news, and no small notifications for sales, new members and unlocked locations. The chat window "
            + "still lists what happens on the marketplace."),
        new Feature(ChatNotices, "Chat message notifications",
            "Off: a new chat message no longer shows as a small notification in the corner. The chat button still "
            + "counts unread messages."),
        new Feature(Looks, "Member portraits and name colours",
            "Off: guild mates are shown without the portrait and name colour they picked. They still see yours."),
    };

    /// <summary>The features that belong to a guild: what its owner can switch off, and what a custom tier can lack.</summary>
    public static readonly IReadOnlyList<Feature> GuildWide =
        All.Where(f => f.Id is Grounds or Market or Storage or PartyXp or PartyCombat or Raids).ToList();

    /// <summary>The switch for one piece of a feature, for example one Guild Grounds location.</summary>
    public static string Part(string feature, string part) => feature + ":" + part;
}

/// <summary>
/// The features this player has switched off for themself, in mod-data\features.json. Only what is off is
/// stored, so a feature added by a later version starts on.
/// </summary>
internal sealed class FeatureSettings
{
    private static readonly string s_dir = Path.Combine(OS.GetUserDataDir(), "mod-data");
    private static readonly string s_file = Path.Combine(s_dir, "features.json");

    private readonly HashSet<string> _off = new();

    public event Action? Changed;

    public FeatureSettings()
    {
        try
        {
            if (!File.Exists(s_file)) return;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(s_file));
            foreach (JsonElement id in doc.RootElement.Items("off"))
            {
                if (id.ValueKind == JsonValueKind.String) _off.Add(id.GetString() ?? "");
            }
        }
        catch (Exception e)
        {
            // Unreadable: everything is on, which is how the mod behaved before there were switches.
            ModEntry.Log("Could not read feature settings: " + e.Message);
        }
    }

    public bool IsOff(string feature) => _off.Contains(feature);

    public void Set(string feature, bool on)
    {
        if (!(on ? _off.Remove(feature) : _off.Add(feature))) return;
        Save();
        Changed?.Invoke();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(s_dir);
            string temp = s_file + ".tmp";
            File.WriteAllText(temp, Json.Obj(w =>
            {
                w.WriteStartArray("off");
                foreach (string id in _off.OrderBy(id => id, StringComparer.Ordinal)) w.WriteStringValue(id);
                w.WriteEndArray();
            }));
            File.Move(temp, s_file, overwrite: true);
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not save feature settings: " + e.Message);
        }
    }
}
