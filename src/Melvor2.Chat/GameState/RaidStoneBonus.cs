using System.Globalization;
using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Localization;
using GamesByMalcs.Melvor2.Modifiers;

namespace Melvor2.Chat.GameState;

/// <summary>
/// The bonus a Raid Stone earned at raid level 4, applied as one game modifier while the stone is equipped in
/// the loadout the character wears: more XP, or a shorter interval, in the stone's skills.
///
/// The server only names the kind and the size; what each does is fixed here (the same entries Guild Grounds
/// bonuses use) and the size is capped. The game does not save modifiers: the bonus exists only while the mod
/// keeps it in place, and it is only added or removed on the main thread with a game that is safe to touch.
/// </summary>
internal sealed class RaidStoneBonus
{
    private const long MaxPercent = 25;

    private sealed class Source : INamedObject, IGuildBonusSource
    {
        public ILocalizedString DisplayName { get; } = new LocalizedString("Raid Stone");
    }

    private readonly Source _source = new();
    private Game? _game;
    private ModifierSystem? _modifiers;
    private string _applied = "";
    private string _refused = "";

    /// <summary>
    /// Main thread, game accessible. <paramref name="kind"/> is "xp" or "interval" ("" removes the bonus),
    /// <paramref name="skills"/> the game skills it covers and <paramref name="combat"/> whether it also
    /// covers the combat skills.
    /// </summary>
    public void Update(Game game, string kind, long percent, IReadOnlyList<string> skills, bool combat)
    {
        if (!ReferenceEquals(game, _game))
        {
            // Another save was loaded: the old game, and the modifier with it, are gone.
            _game = game;
            _modifiers = null;
            _applied = "";
            _refused = "";
        }

        string wanted = Build(game, kind, Math.Clamp(percent, 0, MaxPercent), skills, combat);
        if (wanted == _applied || (wanted.Length > 0 && wanted == _refused)) return;

        try
        {
            _modifiers ??= GameAccess.Modifiers(game);
            if (_modifiers == null) throw new InvalidOperationException("modifier system not found");
            _modifiers.Remove(_source);
            _applied = "";
            if (wanted.Length == 0)
            {
                ModEntry.Log("Raid Stone bonus off.");
                return;
            }
            using JsonDocument doc = JsonDocument.Parse(wanted);
            _modifiers.Add(_source, new ModifierValues(game.Data, doc.RootElement));
            _applied = wanted;
            ModEntry.Log("Raid Stone bonus on: " + kind + " " + percent + "% for " + string.Join(", ", skills));
        }
        catch (Exception e)
        {
            // The game refused it. Do not retry the same set every tick.
            _refused = wanted;
            ModEntry.Log("Raid Stone bonus not applied: " + e.Message);
        }
    }

    private static string Build(Game game, string kind, long percent, IReadOnlyList<string> skills, bool combat)
    {
        if (percent <= 0 || (kind != "xp" && kind != "interval")) return "";
        // A set, so a skill named twice is not boosted twice.
        var entries = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string skill in skills)
        {
            foreach (string entry in GroundsBonus.Entries((kind == "xp" ? "xp:" : "speed:") + skill, percent)) entries.Add(entry);
        }
        if (combat && kind == "xp")
        {
            // Combat has no single experience pool: one entry per combat skill, as the party bonus does.
            CombatEntity? fight = CombatAccess.Find(game);
            if (fight != null)
            {
                string value = (percent / 100.0).ToString(CultureInfo.InvariantCulture);
                foreach (var level in fight.Player.CombatLevels.ActiveLevels.Keys)
                {
                    entries.Add("{\"Stat\":{\"StatsType\":\"MelvorBase:Experience\",\"Name\":\"PercentXPGained\"},\"LocalContext\":{\"Component\":{\"Entity\":"
                        + JsonSerializer.Serialize(level.Component.Entity.Id) + ",\"Component\":" + JsonSerializer.Serialize(level.Component.Id)
                        + "}},\"Value\":" + value + "}");
                }
            }
        }
        return entries.Count == 0 ? "" : "{\"Global\":[],\"Component\":[" + string.Join(",", entries) + "]}";
    }
}
