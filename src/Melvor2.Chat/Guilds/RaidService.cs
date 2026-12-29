using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Combat;
using Godot;
using Melvor2.Chat.GameState;

namespace Melvor2.Chat.Guilds;

internal sealed record RaidRecipe(string Skill, string Name, string Gem, string Ore, long Qty, List<string> Skills, bool Interval);

/// <summary>A Raid Stone. L4Kind is "xp" or "interval" once level 4 is earned; L5Id names the guild bonus once level 5 is.</summary>
internal sealed record RaidStone(string Id, string Skill, string OwnerId, string OwnerName, string L4Kind, long L4Value, string L5Id, long L5Value, string Tablet)
{
    public bool InTablet => Tablet.Length > 0;
}

internal sealed record RaidLevel(int Level, double Percent, long Floor, long Ceil, long Xp, long Seconds, double Mult, string Extra);

internal sealed record RaidBonusKind(string Id, string Name, long Value);

internal sealed record RaidFighter(string Id, string Name, long Level, long Hp, long MaxHp, bool Alive, bool Left, long Dps, long Damage, bool Helper, string Skill);

internal sealed record RaidReward(long Gold, string Item, long Qty, string L4Kind, long L4Value, string L5Id, long L5Value);

/// <summary>A raid as the server has it. State is "waiting", "fighting", "won", "lost" or "void".</summary>
internal sealed record RaidFight(string Id, string GuildId, int Level, string State, string LeaderId, string BossId, string BossArea, string BossName,
    long BossLevel, long Hp, long MaxHp, double DamageFactor, long StartedAt, string Reason, bool Invited, List<RaidFighter> Fighters, RaidReward? Reward)
{
    public bool Live => State is "waiting" or "fighting";
}

/// <summary>What a guild sync says about a raid, for the Raid Request popup.</summary>
internal sealed record RaidCall(string GuildId, string FightId, int Level, string Leader, string Boss);

/// <summary>Everything the raid screens show for one guild.</summary>
internal sealed class RaidView
{
    public long Rev;
    /// <summary>When this view came from the server. My stones are listed in every guild's view; the newest one counts.</summary>
    public DateTime LoadedUtc;
    public bool Off;
    public bool Unlocked;
    public long Level;
    public long Xp;
    public long XpNeed;
    public long GoldBonus;
    public long WeekEnd;
    public string Weekly = "";
    public HashSet<int> Cleared = new();
    public int MinParty = 2;
    public int MaxParty = 5;
    public int TabletSlots = 50;
    public long PlayerBonus = 5;
    public long BonusCap = 25;
    public long TogetherXp;
    public long TogetherMinutes;
    public long TogetherMates = 1;
    public List<RaidLevel> Levels = new();
    public List<RaidRecipe> Recipes = new();
    public List<RaidBonusKind> BonusList = new();
    public Dictionary<string, long> Bonuses = new();
    public List<RaidStone> Stones = new();
    public List<RaidStone> Tablet = new();
    public List<RaidFight> Fights = new();
}

/// <summary>
/// Guild raids, the mod's side. The guild server owns every raid: the boss's health, who is in, who is
/// alive and the result. This class:
///   - loads what the raid screens show, and makes, destroys and moves Raid Stones;
///   - remembers which stone is equipped in which loadout (on this PC, per character: the game knows nothing
///     about stones);
///   - while I am in a raid, reports every couple of seconds the damage my character dealt to its copy of the
///     boss and my health, and takes the server's answer as the truth. My game never says "we won".
///   - keeps the lifetime gold count (<see cref="RaidGold"/>) raid gold is a share of.
///
/// Making a stone takes the gems and ore out of the bank and writes the save, notes it in a journal, and only
/// then tells the server; a clear "no" puts the items back. Rewards arrive as claims and are applied by
/// <see cref="MarketService"/>.
///
/// The game is only touched from <see cref="Tick"/> and <see cref="Frame"/> and from the screens' buttons,
/// all on the main thread with a game from ModEntry.CurrentGame().
/// </summary>
internal sealed class RaidService
{
    private const double FightTickSeconds = 2;
    private const double WaitTickSeconds = 3;

    private static readonly string s_dir = Path.Combine(OS.GetUserDataDir(), "mod-data");
    private static readonly string s_file = Path.Combine(s_dir, "raid-journal.json");

    /// <summary>Gems and ore already taken out of the bank for a stone the server has not confirmed yet.</summary>
    private sealed class PendingStone
    {
        public string Nonce = "";
        public string GuildId = "";
        public string Skill = "";
        public string Gem = "";
        public string Ore = "";
        public int Qty;
        public bool Refund;
        public bool InFlight;
        public DateTime RetryAt;
    }

    private readonly GuildService _guilds;
    private readonly RaidGold _gold = new();
    private readonly RaidBoss _boss = new();
    private readonly List<PendingStone> _pending = new();
    private readonly Dictionary<string, long> _loadedRev = new();
    private readonly Dictionary<string, long> _serverRev = new();
    private readonly HashSet<string> _loading = new();
    private readonly HashSet<string> _called = new();

    /// <summary>"character|loadout id" to stone id.</summary>
    private readonly Dictionary<string, string> _equipped = new();

    /// <summary>My last damage per second above zero, per character: the footer figure is 0 outside a fight.</summary>
    private readonly Dictionary<string, long> _lastDps = new();

    private string _bonusKey = "";
    private int _ticks;
    private double _sinceTick;
    private bool _tickInFlight;
    private bool _entering;
    private bool _leftStale;
    private bool _askedViews;

    public Dictionary<string, RaidView> Views { get; } = new();

    /// <summary>Bonus id to percent from the Guild Tablets of my guilds (the best of each), as of the last sync.</summary>
    public Dictionary<string, long> Bonuses { get; private set; } = new();

    /// <summary>The raid I am in: its waiting area or its fight. Null when I am in none.</summary>
    public RaidFight? Current { get; private set; }

    /// <summary>The raid I was in, once it is over, until the player has seen the result.</summary>
    public RaidFight? Result { get; private set; }

    /// <summary>True while a request the player started is on its way, so buttons can be disabled.</summary>
    public bool Busy => _entering || _pending.Any(p => p.InFlight);

    /// <summary>True while my character is in a raid fight (so shared-fight damage is left out of it).</summary>
    public bool Fighting => Current?.State == "fighting" && _boss.Active;

    /// <summary>Raised on the main thread when anything the raid screens show changes.</summary>
    public event Action? Changed;

    /// <summary>A line for the player: a result, or why something did not work.</summary>
    public event Action<string>? Notice;

    /// <summary>A guild mate is asking me to join their raid.</summary>
    public event Action<RaidCall>? Called;

    /// <summary>Something happened in my raid that everyone in it hears about: (title, detail, a fighter fell or left).</summary>
    public event Action<string, string, bool>? News;

    public RaidService(GuildService guilds)
    {
        _guilds = guilds;
        guilds.Synced += OnSynced;
        LoadJournal();
    }

    private static bool Flag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static double Number(JsonElement element, string name, double fallback = 0) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble() : fallback;

    /// <summary>True when raids run for me in this guild: the owner allows them and I have not switched them off.</summary>
    public bool On(string guildId) => _guilds.FeatureOn(guildId, Features.Raids);

    // ---- reading ----

    public bool NeedsLoad(string guildId) =>
        !_loadedRev.TryGetValue(guildId, out long loaded) || (_serverRev.TryGetValue(guildId, out long server) && server != loaded);

    public void Load(string guildId, bool force = false)
    {
        if (!_guilds.Enabled || _loading.Contains(guildId) || (!force && !NeedsLoad(guildId))) return;
        _loading.Add(guildId);
        GuildApi.Get($"/guilds/{guildId}/raid", result =>
        {
            _loading.Remove(guildId);
            if (!result.Ok)
            {
                // A server from before raids answers 404.
                if (result.Status != 403 && result.Status != 404) Notice?.Invoke(result.ErrorMessage);
                return;
            }
            JsonElement body = result.Body;
            var view = new RaidView
            {
                Rev = body.Long("rev"),
                LoadedUtc = DateTime.UtcNow,
                Off = Flag(body, "off"),
                Unlocked = Flag(body, "unlocked"),
                Level = body.Long("level"),
                Xp = body.Long("xp"),
                XpNeed = body.Long("xpNeed"),
                GoldBonus = body.Long("goldBonus"),
                WeekEnd = body.Long("weekEnd"),
                Weekly = body.Str("weekly"),
            };
            if (body.TryGetProperty("cleared", out JsonElement cleared) && cleared.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement level in cleared.EnumerateArray())
                {
                    if (level.ValueKind == JsonValueKind.Number && level.TryGetInt32(out int n)) view.Cleared.Add(n);
                }
            }
            if (body.Child("rules") is JsonElement rules)
            {
                view.MinParty = (int)rules.Long("minParty", 2);
                view.MaxParty = (int)rules.Long("maxParty", 5);
                view.TabletSlots = (int)Math.Clamp(rules.Long("tabletSlots", 50), 1, 200);
                view.PlayerBonus = rules.Long("playerBonus", 5);
                view.BonusCap = rules.Long("bonusCap", 25);
                view.TogetherXp = rules.Long("togetherXp");
                view.TogetherMinutes = rules.Long("togetherMinutes");
                view.TogetherMates = Math.Max(1, rules.Long("togetherMates", 1));
                view.Levels = rules.Items("levels").Select(l => new RaidLevel((int)l.Long("level"), Number(l, "pct"), l.Long("floor"), l.Long("ceil"),
                    l.Long("xp"), l.Long("seconds"), Number(l, "mult", 1), l.Str("extra"))).ToList();
            }
            view.Recipes = body.Items("recipes").Select(r => new RaidRecipe(r.Str("skill"), r.Str("name"), r.Str("gem"), r.Str("ore"), r.Long("qty"),
                r.Items("skills").Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!).ToList(), Flag(r, "interval"))).ToList();
            view.BonusList = body.Items("bonusList").Select(b => new RaidBonusKind(b.Str("id"), b.Str("name"), b.Long("value"))).ToList();
            foreach (JsonElement bonus in body.Items("bonuses")) view.Bonuses[bonus.Str("id")] = bonus.Long("value");
            view.Stones = body.Items("stones").Select(ReadStone).ToList();
            view.Tablet = body.Items("tablet").Select(ReadStone).ToList();
            view.Fights = body.Items("fights").Select(ReadFight).ToList();

            _loadedRev[guildId] = view.Rev;
            if (!_serverRev.TryGetValue(guildId, out long known) || known < view.Rev) _serverRev[guildId] = view.Rev;
            Views[guildId] = view;
            Changed?.Invoke();
        });
    }

    private static RaidStone ReadStone(JsonElement s)
    {
        JsonElement? l4 = s.Child("l4");
        JsonElement? l5 = s.Child("l5");
        return new RaidStone(s.Str("id"), s.Str("skill"), s.Str("ownerId"), s.Str("ownerName"),
            l4?.Str("kind") ?? "", l4?.Long("value") ?? 0, l5?.Str("id") ?? "", l5?.Long("value") ?? 0, s.Str("tablet"));
    }

    private static RaidFight ReadFight(JsonElement f)
    {
        JsonElement? boss = f.Child("boss");
        RaidReward? reward = null;
        if (f.Child("reward") is JsonElement r)
        {
            JsonElement? l4 = r.Child("l4");
            JsonElement? l5 = r.Child("l5");
            reward = new RaidReward(r.Long("gold"), r.Str("item"), r.Long("qty"), l4?.Str("kind") ?? "", l4?.Long("value") ?? 0, l5?.Str("id") ?? "", l5?.Long("value") ?? 0);
        }
        return new RaidFight(f.Str("id"), f.Str("guildId"), (int)f.Long("level"), f.Str("state"), f.Str("leaderId"),
            boss?.Str("id") ?? "", boss?.Str("area") ?? "", boss?.Str("name") ?? "", f.Long("bossLevel"), f.Long("hp"), f.Long("maxHp"),
            Math.Clamp(Number(f, "damage", 1), 1, 2), f.Long("startedAt"), f.Str("reason"), Flag(f, "invited"),
            f.Items("fighters").Select(x => new RaidFighter(x.Str("id"), x.Str("name"), x.Long("level"), x.Long("hp"), x.Long("maxHp"),
                Flag(x, "alive"), Flag(x, "left"), x.Long("dps"), x.Long("damage"), Flag(x, "helper"), x.Str("skill"))).ToList(),
            reward);
    }

    private void OnSynced(JsonElement body)
    {
        // Load every guild's raid view once a session, so my stones are known before the tab is opened.
        if (!_askedViews && _guilds.Guilds.Count > 0)
        {
            _askedViews = true;
            foreach (GuildInfo mine in _guilds.Guilds.Where(g => On(g.Id))) Load(mine.Id, force: true);
        }

        var best = new Dictionary<string, long>();
        bool sawMine = false;
        foreach (JsonElement guild in body.Items("guilds"))
        {
            string guildId = guild.Str("id");
            // Absent while raids are off for the guild, and on a server from before raids.
            if (guild.Child("raid") is not JsonElement raid) continue;
            _serverRev[guildId] = raid.Long("rev");
            if (!On(guildId)) continue;
            foreach (JsonElement bonus in raid.Items("bonuses"))
            {
                string id = bonus.Str("id");
                long value = bonus.Long("value");
                if (id.Length > 0 && value > 0 && (!best.TryGetValue(id, out long had) || value > had)) best[id] = value;
            }
            foreach (JsonElement fight in raid.Items("fights"))
            {
                string fightId = fight.Str("id");
                bool mine = Flag(fight, "mine");
                sawMine |= mine;
                if (Flag(fight, "invited") && !mine && Current == null && fight.Str("state") == "waiting" && _called.Add(fightId))
                {
                    Called?.Invoke(new RaidCall(guildId, fightId, (int)fight.Long("level"), fight.Str("leader"), fight.Str("boss")));
                }
                // A raid from before the game was closed: I am not fighting it any more, so step out of it.
                if (mine && Current == null && !_entering && !_leftStale)
                {
                    _leftStale = true;
                    GuildApi.Post($"/guilds/{guildId}/raid/fights/{fightId}/leave", "{}", _ => { });
                }
            }
        }
        if (!sawMine) _leftStale = false;
        string key = string.Join(";", best.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => b.Key + "=" + b.Value));
        Bonuses = best;
        if (key != _bonusKey)
        {
            _bonusKey = key;
            Changed?.Invoke();
        }
    }

    // ---- lifetime gold, loadouts, what I bring into a raid ----

    public long LifetimeGold(Game game) => _gold.Total(game);

    private static string? LoadoutId(Game game) => CombatAccess.Find(game)?.Loadouts.CurrentLoadout?.Data.Id;

    /// <summary>The name of the loadout the character is wearing now.</summary>
    public static string LoadoutName(Game game) => CombatAccess.Find(game)?.Loadouts.CurrentLoadout?.Name ?? "";

    /// <summary>Every stone of mine the server has told me about, by id.</summary>
    private IEnumerable<RaidStone> MyStones() =>
        Views.Values.OrderByDescending(v => v.LoadedUtc).SelectMany(v => v.Stones).GroupBy(s => s.Id).Select(g => g.First());

    /// <summary>The id of the stone equipped in the loadout the character wears now, or "".</summary>
    public string EquippedId(Game game)
    {
        string? loadout = LoadoutId(game);
        return loadout != null && _equipped.TryGetValue(game.CharacterName + "|" + loadout, out string? id) ? id : "";
    }

    /// <summary>The game skills a stone's level 4 bonus covers.</summary>
    public IReadOnlyList<string> SkillsOf(string stoneSkill) =>
        Views.Values.SelectMany(v => v.Recipes).FirstOrDefault(r => r.Skill == stoneSkill)?.Skills ?? new List<string> { stoneSkill };

    /// <summary>The stone equipped in the current loadout, if it is still mine and not in a Guild Tablet.</summary>
    public RaidStone? Equipped(Game game)
    {
        string id = EquippedId(game);
        return id.Length == 0 ? null : MyStones().FirstOrDefault(s => s.Id == id && !s.InTablet);
    }

    /// <summary>Puts a stone into the Raid Stone slot of the loadout worn now; null empties the slot.</summary>
    public void Equip(Game game, string? stoneId)
    {
        string? loadout = LoadoutId(game);
        if (loadout == null)
        {
            Notice?.Invoke("Your loadouts are not available right now.");
            return;
        }
        if (Current != null)
        {
            Notice?.Invoke("You cannot change your Raid Stone during a raid.");
            return;
        }
        string key = game.CharacterName + "|" + loadout;
        if (stoneId == null) _equipped.Remove(key);
        else _equipped[key] = stoneId;
        SaveJournal();
        Changed?.Invoke();
    }

    private static int SkillLevel(Game game, string skill) =>
        game.Entities.TryGetObjectById("MelvorBase:" + skill, out GameEntity? entity) && entity is ILeveledEntity<ExperienceComponent> leveled
            ? Math.Clamp(leveled.Experience.Level, 1, 1000) : 1;

    /// <summary>What every request that enters a raid carries: my stone, combat figures, lifetime gold.</summary>
    private string? Entry(Game game, Action<Utf8JsonWriter>? extra, out string body)
    {
        body = "";
        RaidStone? stone = Equipped(game);
        if (stone == null) return "Equip a Raid Stone in this loadout first.";
        CombatEntity? combat = CombatAccess.Find(game);
        if (combat == null) return "Combat is not available right now.";

        _gold.Read(game);
        long gold = _gold.Total(game);
        int level = Math.Max(1, CombatAccess.Level(combat));
        // What the gear worn right now can do, not what the last fight happened to show. Only when the game's
        // hit figures cannot be read does it fall back to the damage measured in the last fight.
        long dps = (long)Math.Round(CombatAccess.GearDps(combat));
        if (dps <= 0) dps = Math.Max((long)Math.Round(CombatAccess.Dps(combat)), _lastDps.GetValueOrDefault(game.CharacterName));
        int maxHp = Math.Max(1, combat.Player.Health.Max);
        int skillLevel = SkillLevel(game, stone.Skill);
        body = Json.Obj(w =>
        {
            extra?.Invoke(w);
            w.WriteString("stone", stone.Id);
            w.WriteStartObject("combat");
            w.WriteNumber("level", Math.Min(level, 100000));
            w.WriteNumber("dps", Math.Clamp(dps, 0, 1_000_000_000));
            w.WriteNumber("maxHp", maxHp);
            w.WriteEndObject();
            w.WriteNumber("gold", Math.Max(0, gold));
            w.WriteNumber("skillLevel", skillLevel);
        });
        return null;
    }

    // ---- stones ----

    /// <summary>Why this stone cannot be made right now, or null.</summary>
    public static string? WhyNotCraftable(Game game, RaidRecipe recipe)
    {
        Item? gem = BankAccess.FindItem(game, recipe.Gem);
        Item? ore = BankAccess.FindItem(game, recipe.Ore);
        if (gem == null || ore == null) return "Your game does not have the items this stone is made from.";
        if (recipe.Qty < 1 || recipe.Qty > int.MaxValue) return "This recipe is not valid.";
        if (BankAccess.Owned(game, gem) < recipe.Qty || BankAccess.Owned(game, ore) < recipe.Qty)
        {
            return "You need " + recipe.Qty.ToString("N0") + " " + BankAccess.Name(gem, 2) + " and " + recipe.Qty.ToString("N0") + " " + BankAccess.Name(ore, 2) + ".";
        }
        return null;
    }

    /// <summary>Takes the gems and ore out of the bank now and makes the stone. Main thread, with the game.</summary>
    public void Craft(Game game, string guildId, RaidRecipe recipe)
    {
        string? blocked = WhyNotCraftable(game, recipe);
        if (blocked != null)
        {
            Notice?.Invoke(blocked);
            return;
        }
        Item gem = BankAccess.FindItem(game, recipe.Gem)!;
        Item ore = BankAccess.FindItem(game, recipe.Ore)!;
        int qty = (int)recipe.Qty;
        string? error = BankAccess.Move(game, add: false, (gem, qty), (ore, qty));
        if (error != null)
        {
            Notice?.Invoke(error);
            return;
        }
        // Saved and journalled before the server hears about it: from here on the stone is either made or
        // the items are put back, even if the game closes right now.
        BankAccess.SaveNow(game);
        var pending = new PendingStone { Nonce = Guid.NewGuid().ToString("N"), GuildId = guildId, Skill = recipe.Skill, Gem = recipe.Gem, Ore = recipe.Ore, Qty = qty };
        _pending.Add(pending);
        SaveJournal();
        Notice?.Invoke("Creating a " + recipe.Name + " Raid Stone...");
        Submit(pending);
        Changed?.Invoke();
    }

    private void Submit(PendingStone pending)
    {
        pending.InFlight = true;
        string body = Json.Obj(w =>
        {
            w.WriteString("skill", pending.Skill);
            w.WriteString("nonce", pending.Nonce);
        });
        GuildApi.Post($"/guilds/{pending.GuildId}/raid/stones", body, result =>
        {
            pending.InFlight = false;
            if (result.Ok)
            {
                _pending.Remove(pending);
                SaveJournal();
                Notice?.Invoke("Raid Stone created.");
                Load(pending.GuildId, force: true);
            }
            else if (result.Status is >= 400 and < 500 && result.Status != 429 && result.Status != 408)
            {
                // A clear "no" (too many stones, raids switched off...): the gems and ore go back.
                pending.Refund = true;
                SaveJournal();
                Notice?.Invoke(result.ErrorMessage + " Your gems and ore are being returned.");
            }
            else
            {
                // No answer: unknown whether it was made. The same request goes again later; its id makes the
                // server treat a repeat as the same stone.
                pending.RetryAt = DateTime.UtcNow.AddSeconds(30);
                Notice?.Invoke("Could not reach the guild server. Creating the stone will be retried.");
            }
            Changed?.Invoke();
        });
    }

    public void Destroy(string guildId, string stoneId) =>
        Run("DELETE", "/raid/stones/" + stoneId, null, guildId, "Raid Stone destroyed.");

    /// <summary>Puts my stone into a guild's tablet, or takes a stone out of it.</summary>
    public void SetTablet(string guildId, string stoneId, bool on)
    {
        string body = Json.Obj(w =>
        {
            w.WriteString("stone", stoneId);
            w.WriteBoolean("on", on);
        });
        Run("POST", $"/guilds/{guildId}/raid/tablet", body, guildId,
            on ? "The stone is in the Guild Tablet. Its guild bonus now counts for everyone." : "The stone is out of the Guild Tablet.");
    }

    private void Run(string method, string path, string? json, string guildId, string success)
    {
        if (!_guilds.Enabled) return;
        GuildApi.Send(method, path, json, result =>
        {
            Notice?.Invoke(result.Ok ? success : result.ErrorMessage);
            // A stone can sit in another guild's tablet: refresh every view that lists my stones.
            foreach (string id in Views.Keys.Append(guildId).Distinct().ToList()) Load(id, force: true);
            _guilds.SyncSoon();
            Changed?.Invoke();
        });
    }

    // ---- entering and leaving a raid ----

    /// <summary>Opens a waiting area for a level; my game picks the boss.</summary>
    public void Open(Game game, string guildId, int level)
    {
        if (Current != null || _entering) return;
        CombatEntity? me = CombatAccess.Find(game);
        BossPick? boss = RaidBoss.Pick(game, me == null ? 1 : CombatAccess.Level(me));
        if (boss == null)
        {
            Notice?.Invoke("No boss could be picked: your game has no combat areas.");
            return;
        }
        string? error = Entry(game, w =>
        {
            w.WriteNumber("level", level);
            w.WriteStartObject("boss");
            w.WriteString("id", boss.EnemyId);
            w.WriteString("area", boss.AreaId);
            w.WriteString("name", boss.Name);
            w.WriteEndObject();
        }, out string body);
        if (error != null)
        {
            Notice?.Invoke(error);
            return;
        }
        Enter(guildId, $"/guilds/{guildId}/raid/fights", body, "Waiting area opened. Send a Raid Request to call your guild mates.");
    }

    public void Join(Game game, string guildId, string fightId)
    {
        if (Current != null || _entering) return;
        string? error = Entry(game, null, out string body);
        if (error != null)
        {
            Notice?.Invoke(error);
            return;
        }
        Enter(guildId, $"/guilds/{guildId}/raid/fights/{fightId}/join", body, "You are in the waiting area.");
    }

    private void Enter(string guildId, string path, string body, string success)
    {
        _entering = true;
        Changed?.Invoke();
        GuildApi.Post(path, body, result =>
        {
            _entering = false;
            if (result.Ok && result.Body.Child("fight") is JsonElement fight)
            {
                Result = null;
                Current = ReadFight(fight);
                _sinceTick = 0;
                Notice?.Invoke(success);
            }
            else
            {
                Notice?.Invoke(result.ErrorMessage);
            }
            Load(guildId, force: true);
            Changed?.Invoke();
        });
    }

    /// <summary>Sends a Raid Request to every guild mate who is online.</summary>
    public void Invite()
    {
        RaidFight? fight = Current;
        if (fight == null) return;
        GuildApi.Post($"/guilds/{fight.GuildId}/raid/fights/{fight.Id}/invite", "{}", result =>
        {
            long sent = result.Ok ? result.Body.Long("invited") : 0;
            Notice?.Invoke(!result.Ok ? result.ErrorMessage
                : sent == 0 ? "No other guild mate is online right now."
                : "Raid Request sent to " + sent + (sent == 1 ? " guild mate." : " guild mates."));
        });
    }

    /// <summary>
    /// A raid in its waiting area with the boss it will really start with. The server's boss was picked for the
    /// leader alone when the waiting area opened; if it is above the weakest fighter now here, another one takes
    /// its place that the whole party can take on. Which one follows from the raid's id and that fighter's level
    /// alone, so everyone waiting sees the boss the leader's game names when the raid starts. A raid that has
    /// started is returned as it is.
    /// </summary>
    public static RaidFight WithBoss(Game game, RaidFight fight)
    {
        if (fight.State != "waiting") return fight;
        long weakest = fight.Fighters.Where(f => !f.Left && f.Level > 0).Select(f => f.Level).DefaultIfEmpty(1).Min();
        int bossLevel = RaidBoss.LevelOf(game, fight.BossId, fight.BossArea);
        if (bossLevel > 0 && bossLevel <= weakest) return fight;
        BossPick? boss = RaidBoss.Pick(game, weakest, fight.Id);
        return boss == null ? fight : fight with { BossId = boss.EnemyId, BossArea = boss.AreaId, BossName = boss.Name };
    }

    /// <summary>The leader starts the fight, against the boss the waiting area shows (see <see cref="WithBoss"/>).</summary>
    public void Start(Game game)
    {
        RaidFight? fight = Current;
        if (fight == null || fight.State != "waiting") return;
        string body = "{}";
        RaidFight shown = WithBoss(game, fight);
        if (shown.BossId != fight.BossId)
        {
            body = Json.Obj(w =>
            {
                w.WriteStartObject("boss");
                w.WriteString("id", shown.BossId);
                w.WriteString("area", shown.BossArea);
                w.WriteString("name", shown.BossName);
                w.WriteEndObject();
            });
        }
        GuildApi.Post($"/guilds/{fight.GuildId}/raid/fights/{fight.Id}/start", body, result =>
        {
            if (result.Ok && result.Body.Child("fight") is JsonElement started && Current?.Id == fight.Id)
            {
                Current = ReadFight(started);
                _sinceTick = FightTickSeconds; // Report straight away, so the fight starts in my game too.
            }
            else if (!result.Ok)
            {
                Notice?.Invoke(result.ErrorMessage);
            }
            Changed?.Invoke();
        });
    }

    /// <summary>Leaves the waiting area, or the fight (which forfeits the reward).</summary>
    public void Leave(string? why = null)
    {
        RaidFight? fight = Current;
        if (fight == null) return;
        Current = null;
        _boss.End(ModEntry.CurrentGame(), stopFight: true);
        GuildApi.Post($"/guilds/{fight.GuildId}/raid/fights/{fight.Id}/leave", "{}", _ => Load(fight.GuildId, force: true));
        Notice?.Invoke(why ?? (fight.State == "fighting" ? "You left the raid. Leaving gives no reward." : "You left the waiting area."));
        Changed?.Invoke();
    }

    /// <summary>The player has seen the result.</summary>
    public void Dismiss()
    {
        Result = null;
        Changed?.Invoke();
    }

    // ---- the part that touches the game ----

    /// <summary>Main thread, twice a second. <paramref name="game"/> is null when the game must not be touched.</summary>
    public void Tick(Game? game)
    {
        if (game == null) return;

        // The gold count and my damage per second are kept up to date outside raids too.
        if (++_ticks >= 10)
        {
            _ticks = 0;
            _gold.Read(game);
        }
        CombatEntity? combat = CombatAccess.Find(game);
        if (combat != null && CombatAccess.IsFighting(combat) && !Fighting)
        {
            long dps = (long)Math.Round(CombatAccess.Dps(combat));
            if (dps > 0 && _lastDps.GetValueOrDefault(game.CharacterName) != dps)
            {
                _lastDps[game.CharacterName] = dps;
                _dpsDirty = true;
            }
        }
        if (_dpsDirty && _ticks == 0)
        {
            _dpsDirty = false;
            SaveJournal();
        }
        if (!_guilds.Enabled) return;

        DateTime now = DateTime.UtcNow;
        foreach (PendingStone pending in _pending.ToList())
        {
            if (pending.InFlight) continue;
            if (pending.Refund)
            {
                Item? gem = BankAccess.FindItem(game, pending.Gem);
                Item? ore = BankAccess.FindItem(game, pending.Ore);
                string? error = gem == null || ore == null ? null : BankAccess.Move(game, add: true, (gem, pending.Qty), (ore, pending.Qty));
                if (error != null) continue; // Bank full: try again on a later tick.
                BankAccess.SaveNow(game);
                _pending.Remove(pending);
                SaveJournal();
                Changed?.Invoke();
            }
            else if (now >= pending.RetryAt)
            {
                Submit(pending);
            }
        }
    }

    private bool _dpsDirty;

    /// <summary>
    /// Main thread, every frame. While I am in a raid this sends my report on a timer. With no game to touch
    /// (paused, a menu, offline progress) nothing is sent during a fight: the server then counts me as having
    /// left after a few seconds, which is the rule for anyone who stops fighting.
    /// </summary>
    public void Frame(Game? game, double delta)
    {
        RaidFight? fight = Current;
        if (fight == null || !_guilds.Enabled)
        {
            if (_boss.Active) _boss.End(game, stopFight: true);
            return;
        }
        if (!On(fight.GuildId))
        {
            Leave("Raids were switched off, so you left the raid.");
            return;
        }

        if (fight.State == "fighting")
        {
            if (game == null) return;
            if (!_boss.Active && !StartBoss(game, fight)) return;
            if (_boss.Abandoned(game))
            {
                Leave("You stopped fighting the boss, so you left the raid. Leaving gives no reward.");
                return;
            }
        }

        _sinceTick += delta;
        if (_tickInFlight || _sinceTick < (fight.State == "fighting" ? FightTickSeconds : WaitTickSeconds)) return;
        _sinceTick = 0;
        SendTick(game, fight);
    }

    private bool StartBoss(Game game, RaidFight fight)
    {
        string? error = _boss.Start(game, fight.BossId, fight.BossArea, fight.MaxHp, fight.BossLevel);
        if (error == null) return true;
        Leave(error + " You left the raid.");
        return false;
    }

    private void SendTick(Game? game, RaidFight fight)
    {
        long dealt = 0;
        string body = "{}";
        if (fight.State == "fighting" && _boss.Active)
        {
            dealt = _boss.TakeDealt();
            (int hp, int maxHp) = _boss.Health();
            // The guild's raid damage bonus is the server's figure: my damage counts for that much more.
            long reported = (long)Math.Floor(dealt * fight.DamageFactor);
            body = Json.Obj(w =>
            {
                w.WriteNumber("dmg", Math.Clamp(reported, 0, 1_000_000_000_000));
                w.WriteNumber("hp", hp);
                w.WriteNumber("maxHp", maxHp);
            });
        }
        _tickInFlight = true;
        GuildApi.Post($"/guilds/{fight.GuildId}/raid/fights/{fight.Id}/tick", body, result =>
        {
            _tickInFlight = false;
            if (Current?.Id != fight.Id) return;
            if (!result.Ok)
            {
                // Not sent, or not answered: the damage is reported again with the next one. The server's
                // limits bound what a repeat could add.
                _boss.GiveBack(dealt);
                if (result.Status is 403 or 404)
                {
                    // The raid is gone (the waiting area closed) or I am no longer in it.
                    Current = null;
                    _boss.End(ModEntry.CurrentGame(), stopFight: true);
                    Notice?.Invoke("The raid is over.");
                    Load(fight.GuildId, force: true);
                    Changed?.Invoke();
                }
                return;
            }
            if (result.Body.Child("fight") is JsonElement answer) Apply(fight, ReadFight(answer));
        });
    }

    /// <summary>Takes the server's view of my raid: fighters who fell or left, the boss's health, the result.</summary>
    private void Apply(RaidFight before, RaidFight now)
    {
        Game? game = ModEntry.CurrentGame();
        string me = _guilds.SteamId;

        foreach (RaidFighter fighter in now.Fighters)
        {
            RaidFighter? was = before.Fighters.FirstOrDefault(f => f.Id == fighter.Id);
            if (was == null) continue;
            string who = fighter.Id == me ? "You" : fighter.Name;
            if (was.Alive && !fighter.Alive && now.State != "waiting")
            {
                News?.Invoke(fighter.Id == me ? "You have fallen" : fighter.Name + " has fallen", "Level " + now.Level + " raid: " + now.BossName, true);
            }
            else if (!was.Left && fighter.Left)
            {
                News?.Invoke(who + " left the raid", "Level " + now.Level + " raid: " + now.BossName, true);
            }
        }
        if (before.State == "waiting")
        {
            string boss = (game == null ? now : WithBoss(game, now)).BossName;
            foreach (RaidFighter gone in before.Fighters.Where(f => f.Id != me && now.Fighters.All(n => n.Id != f.Id)))
            {
                News?.Invoke(gone.Name + " left the waiting area", "Level " + now.Level + " raid: " + boss, false);
            }
        }

        RaidFighter? mine = now.Fighters.FirstOrDefault(f => f.Id == me);
        if (now.State == "fighting" && mine is { Left: true })
        {
            // My reports stopped for too long (the game was paused, asleep or offline).
            Current = null;
            _boss.End(game, stopFight: true);
            Notice?.Invoke("You were away from the raid for too long and count as having left it.");
            Load(now.GuildId, force: true);
            Changed?.Invoke();
            return;
        }

        if (now.Live)
        {
            Current = now;
            if (now.State == "fighting" && game != null) _boss.Mirror(game, now.Hp);
            if (before.State == "waiting" && now.State == "fighting")
            {
                _sinceTick = 0;
                News?.Invoke("The raid has started!", "Level " + now.Level + ": " + now.BossName, false);
            }
            Changed?.Invoke();
            return;
        }

        // Over. The server decided; the rewards arrive as claims with the next guild sync.
        Current = null;
        Result = now;
        _boss.End(game, stopFight: true);
        string detail = "Level " + now.Level + ": " + now.BossName;
        if (now.State == "won") News?.Invoke("Raid won!", detail, false);
        else if (now.State == "lost") News?.Invoke("Raid lost", now.Reason == "timeout" ? "The boss outlasted you. " + detail : "Everyone fell. " + detail, false);
        else News?.Invoke("Raid not counted", detail, false);
        // A win can put a bonus on my stone, and my stones are listed in every guild's view: refresh them all.
        foreach (string id in Views.Keys.Append(now.GuildId).Distinct().ToList()) Load(id, force: true);
        _guilds.SyncSoon();
        Changed?.Invoke();
    }

    // ---- journal ----

    private void LoadJournal()
    {
        try
        {
            if (!File.Exists(s_file)) return;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(s_file));
            JsonElement root = doc.RootElement;
            if (root.Child("equipped") is JsonElement equipped)
            {
                foreach (JsonProperty slot in equipped.EnumerateObject())
                {
                    if (slot.Value.ValueKind == JsonValueKind.String) _equipped[slot.Name] = slot.Value.GetString() ?? "";
                }
            }
            if (root.Child("dps") is JsonElement dps)
            {
                foreach (JsonProperty who in dps.EnumerateObject())
                {
                    if (who.Value.ValueKind == JsonValueKind.Number && who.Value.TryGetInt64(out long n)) _lastDps[who.Name] = n;
                }
            }
            foreach (JsonElement p in root.Items("pending"))
            {
                _pending.Add(new PendingStone
                {
                    Nonce = p.Str("nonce"), GuildId = p.Str("guild"), Skill = p.Str("skill"), Gem = p.Str("gem"), Ore = p.Str("ore"),
                    Qty = (int)p.Long("qty"), Refund = p.Long("refund") == 1,
                });
            }
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not read the raid journal: " + e.Message);
        }
    }

    private void SaveJournal()
    {
        try
        {
            Directory.CreateDirectory(s_dir);
            string json = Json.Obj(w =>
            {
                w.WriteStartObject("equipped");
                foreach ((string slot, string stone) in _equipped) w.WriteString(slot, stone);
                w.WriteEndObject();
                w.WriteStartObject("dps");
                foreach ((string who, long dps) in _lastDps) w.WriteNumber(who, dps);
                w.WriteEndObject();
                w.WriteStartArray("pending");
                foreach (PendingStone p in _pending)
                {
                    w.WriteStartObject();
                    w.WriteString("nonce", p.Nonce);
                    w.WriteString("guild", p.GuildId);
                    w.WriteString("skill", p.Skill);
                    w.WriteString("gem", p.Gem);
                    w.WriteString("ore", p.Ore);
                    w.WriteNumber("qty", p.Qty);
                    w.WriteNumber("refund", p.Refund ? 1 : 0);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            });
            // Write beside, then swap, so a crash never leaves half a journal.
            string temp = s_file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, s_file, overwrite: true);
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not write the raid journal: " + e.Message);
        }
    }
}
