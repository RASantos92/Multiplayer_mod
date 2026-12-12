using System.Text.Json;
using GamesByMalcs.Melvor2;
using Godot;
using Melvor2.Chat.GameState;

namespace Melvor2.Chat.Guilds;

/// <summary>
/// The mod's own count of the gold a character has earned in its lifetime, which raid gold is a share of.
///
/// The game has no single "gold earned" figure, and the bank's balance events also fire for refunds and for
/// gold the mod itself adds. So the count is built from the game's own lifetime statistics for the ways gold
/// is really earned (<see cref="Sources"/>): gold from combat, Firemaking and Slayer, from selling and
/// burying items, and from quest rewards. Marketplace payouts and returns and raid rewards go straight into
/// the bank and appear in none of those statistics, so they are never counted.
///
/// The first time a character is seen the count is seeded with the sum of those statistics. After that only
/// their growth is added, compared with the last reading kept in a journal in mod-data (one entry per
/// character). A statistic that went backwards (another save under the same name) only sets a new starting
/// point. Gold earned while the game was closed is in the statistics too, so it is picked up at the next
/// reading. Main thread only, with a game from ModEntry.CurrentGame().
/// </summary>
internal sealed class RaidGold
{
    /// <summary>The game statistics that count as earning gold. Each keeps one total per currency.</summary>
    public static readonly IReadOnlyList<string> Sources = new[]
    {
        "MelvorBase:CombatCurrencyGained",
        "MelvorBase:FiremakingCurrencyGained",
        "MelvorBase:SlayerCurrencyGained",
        "MelvorBase:BankCurrencyFromSale",
        "MelvorBase:BankCurrencyFromBurying",
        "MelvorBase:QuestCurrencyRewarded",
    };

    private static readonly string s_dir = Path.Combine(OS.GetUserDataDir(), "mod-data");
    private static readonly string s_file = Path.Combine(s_dir, "raid-gold.json");

    private sealed class Entry
    {
        public long Total;
        public Dictionary<string, long> Readings = new();
    }

    private readonly Dictionary<string, Entry> _characters = new();

    public RaidGold() => Load();

    /// <summary>Lifetime gold earned by the loaded character, as of the last reading.</summary>
    public long Total(Game game) => _characters.TryGetValue(game.CharacterName, out Entry? entry) ? entry.Total : 0;

    /// <summary>Reads the statistics and adds what was earned since the last reading.</summary>
    public void Read(Game game)
    {
        string who = game.CharacterName;
        bool seeded = _characters.TryGetValue(who, out Entry? entry);
        if (entry == null) _characters[who] = entry = new Entry();

        bool changed = !seeded;
        foreach (string stat in Sources)
        {
            Dictionary<string, long>? totals = GroundsCounter.Read(game, stat);
            if (totals == null) continue;
            long now = totals.TryGetValue(BankAccess.GoldId, out long gold) ? Math.Max(0, gold) : 0;
            bool known = entry.Readings.TryGetValue(stat, out long before);
            if (known && now == before) continue;

            // A new character's count starts at what the game has already counted. Later, a statistic seen
            // for the first time (added by a game update) or one that went backwards credits nothing.
            if (!seeded) entry.Total += now;
            else if (known && now > before) entry.Total += now - before;
            entry.Readings[stat] = now;
            changed = true;
        }
        if (changed) Save();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(s_file)) return;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(s_file));
            if (doc.RootElement.Child("characters") is not JsonElement characters) return;
            foreach (JsonProperty character in characters.EnumerateObject())
            {
                var entry = new Entry { Total = Math.Max(0, character.Value.Long("total")) };
                if (character.Value.Child("readings") is JsonElement readings)
                {
                    foreach (JsonProperty reading in readings.EnumerateObject())
                    {
                        if (reading.Value.ValueKind == JsonValueKind.Number && reading.Value.TryGetInt64(out long n)) entry.Readings[reading.Name] = n;
                    }
                }
                _characters[character.Name] = entry;
            }
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not read the raid gold journal: " + e.Message);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(s_dir);
            string json = Json.Obj(w =>
            {
                w.WriteStartObject("characters");
                foreach ((string who, Entry entry) in _characters)
                {
                    w.WriteStartObject(who);
                    w.WriteNumber("total", entry.Total);
                    w.WriteStartObject("readings");
                    foreach ((string stat, long n) in entry.Readings) w.WriteNumber(stat, n);
                    w.WriteEndObject();
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            });
            // Write beside, then swap, so a crash never leaves half a journal.
            string temp = s_file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, s_file, overwrite: true);
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not write the raid gold journal: " + e.Message);
        }
    }
}
