using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Entities.Quests;
using Godot;
using Melvor2.Chat.Guilds;

namespace Melvor2.Chat;

/// <summary>One portrait a player can pick: a picture the game ships for one of its characters.</summary>
internal sealed record PortraitChoice(string Id, string Name, Texture2D Icon);

/// <summary>
/// How a guild member shows up to their guild mates: a portrait borrowed from one of the game's characters
/// and a colour for their name. The server only keeps the portrait's game id and the colour's number in
/// <see cref="Palette"/>; the pictures come from the game on each player's own PC.
/// </summary>
internal static class Looks
{
    /// <summary>
    /// Name colours, picked to stay readable on the game's dark panels. The first is "no colour". The order
    /// is what the server stores, so only ever add to the end (the server accepts 0 to 15).
    /// </summary>
    public static readonly (string Name, Color Color)[] Palette =
    {
        ("Default", new Color("E2DBCD")),
        ("Red", new Color("F2706B")),
        ("Orange", new Color("F5A04A")),
        ("Gold", new Color("F2CC4D")),
        ("Lime", new Color("A9DC5B")),
        ("Green", new Color("58C878")),
        ("Teal", new Color("4FD1C5")),
        ("Sky", new Color("6CB8F5")),
        ("Blue", new Color("8C9CFA")),
        ("Purple", new Color("B98CF5")),
        ("Pink", new Color("F08CC8")),
        ("Rose", new Color("F5A3A3")),
        ("Silver", new Color("B9C2CC")),
    };

    private static readonly Dictionary<string, Texture2D?> s_cache = new();
    private static List<PortraitChoice>? s_choices;

    /// <summary>
    /// Portraits the mod brings itself, as pictures inside its DLL (Assets\portrait_Name.png). Their ids have
    /// the same Namespace:Name shape as the game's, so the server stores them unchanged. A guild mate on a
    /// version without a picture sees that member without a portrait. Never rename one that has been released.
    /// </summary>
    public const string ModNamespace = "Melvor2Guilds:";
    private static readonly (string Name, string Title)[] s_modPortraits =
    {
        ("XmasSanta", "Father Winter"), ("XmasElfArcher", "Elf Archer"), ("XmasSnowmanWizard", "Snowman Wizard"), ("XmasReindeer", "Reindeer"),
        ("XmasGingerbreadKnight", "Gingerbread Knight"), ("XmasHollyMage", "Holly Mage"), ("XmasNutcracker", "Nutcracker"), ("XmasYeti", "Yeti"),
        ("XmasMrsClaus", "Mother Winter"), ("XmasIceFairy", "Ice Fairy"), ("XmasPenguin", "Penguin"), ("XmasKrampus", "Krampus"),
        ("XmasStoryteller", "Storyteller"), ("XmasChristmasTree", "Festive Tree"), ("XmasAngel", "Angel"), ("XmasCatKnight", "Cat Knight"),
    };

    private static Texture2D? ModPortrait(string id)
    {
        string name = id.Substring(ModNamespace.Length);
        return name.Length > 0 && name.All(char.IsLetterOrDigit) ? Icons.Art("portrait_" + name + ".png") : null;
    }

    /// <summary>False when the player switched other people's portraits and colours off for themselves.</summary>
    public static bool Shown(GuildService guilds) => !guilds.Mine.IsOff(Features.Looks);

    /// <summary>The colour for a palette number, or null for "no colour" and numbers this version does not know.</summary>
    public static Color? ColorOf(long index) => index > 0 && index < Palette.Length ? Palette[index].Color : null;

    /// <summary>Draws a label's or button's text in a member's colour. Does nothing for "no colour".</summary>
    public static void Tint(Control control, long index)
    {
        if (ColorOf(index) is not Color color) return;
        if (control is Button)
        {
            foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" })
            {
                control.AddThemeColorOverride(state, color);
            }
        }
        else
        {
            control.AddThemeColorOverride("font_color", color);
        }
    }

    /// <summary>The same colour as a BBCode tag pair around already-escaped text.</summary>
    public static string Bbcode(string escaped, long index) =>
        ColorOf(index) is Color color ? "[color=#" + color.ToHtml(false) + "]" + escaped + "[/color]" : escaped;

    /// <summary>
    /// Every portrait the game has: its story characters, then the extra pictures it offers when the player
    /// names a character. A picture used by several of them is listed once.
    /// </summary>
    public static IReadOnlyList<PortraitChoice> Choices(Game game)
    {
        if (s_choices != null) return s_choices;
        var list = new List<PortraitChoice>();
        var seen = new HashSet<string>();
        void Add(string id, string name, Texture2D? icon)
        {
            if (icon == null || icon is PlaceholderTexture2D) return;
            string key = icon.ResourcePath.Length > 0 ? icon.ResourcePath : id;
            if (seen.Add(key)) list.Add(new PortraitChoice(id, name, icon));
        }
        try
        {
            foreach (NPC npc in game.Data.Database.GetRegistry<NPC>().GetAllObjects().OrderBy(n => n.Id, StringComparer.Ordinal))
            {
                if (npc.NPCType == NPCTypeEnum.System) continue;
                Add(npc.Id, npc.DisplayName.Text, npc.Icon);
            }
            int number = 0;
            foreach (CustomNPCIcon extra in game.Data.Database.GetRegistry<CustomNPCIcon>().GetAllObjects().OrderBy(n => n.Id, StringComparer.Ordinal))
            {
                number++;
                Add(extra.Id, "Portrait " + number, extra.Icon);
            }
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not list the game's portraits: " + e.Message);
        }
        // The mod's own portraits, after the game's.
        foreach ((string name, string title) in s_modPortraits) Add(ModNamespace + name, title, ModPortrait(ModNamespace + name));
        s_choices = list;
        return list;
    }

    /// <summary>
    /// The picture for a portrait id, or null when it is empty or this game version does not have it (a
    /// guild mate on a newer game, say), in which case the member is simply shown without one.
    /// </summary>
    public static Texture2D? Portrait(string id)
    {
        if (id.Length == 0) return null;
        if (s_cache.TryGetValue(id, out Texture2D? known)) return known;
        if (id.StartsWith(ModNamespace, StringComparison.Ordinal)) return s_cache[id] = ModPortrait(id);
        Game? game = ModEntry.CurrentGame();
        if (game == null) return null; // Not cached: ask again once a game is loaded.
        Texture2D? icon = null;
        try
        {
            if (game.Data.TryGetObject<NPC>(id, out NPC? npc)) icon = npc.Icon;
            else if (game.Data.TryGetObject<CustomNPCIcon>(id, out CustomNPCIcon? extra)) icon = extra.Icon;
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not load portrait " + id + ": " + e.Message);
        }
        if (icon is PlaceholderTexture2D) icon = null;
        s_cache[id] = icon;
        return icon;
    }

    /// <summary>A member's portrait if they picked one and I have not switched looks off.</summary>
    public static Texture2D? PortraitOf(GuildService guilds, MemberInfo? member) =>
        member == null || !Shown(guilds) ? null : Portrait(member.Portrait);

    /// <summary>A member's colour number, or 0 when I have switched looks off.</summary>
    public static long ColorOf(GuildService guilds, MemberInfo? member) =>
        member == null || !Shown(guilds) ? 0 : member.Color;

    /// <summary>A square picture of the given size, for the front of a row.</summary>
    public static TextureRect Picture(Texture2D? icon, float size) => new()
    {
        Texture = icon,
        CustomMinimumSize = new Vector2(size, size),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };
}
