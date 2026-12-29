using System.Globalization;
using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Localization;
using GamesByMalcs.Melvor2.Modifiers;

namespace Melvor2.Chat.GameState;

/// <summary>A monster picked as a raid boss: stable game ids, and its name for players whose game lacks it.</summary>
internal sealed record BossPick(string EnemyId, string AreaId, string Name);

/// <summary>
/// My game's copy of a raid boss. Every fighter fights the same monster in their own game; the guild server
/// owns the boss's real health. This class:
///   - starts the fight against the boss with the game's own "fight this enemy" call;
///   - makes the local copy as tough as the server's boss with ordinary game modifiers (more health, damage
///     scaled to the boss's level) and switches the game's death penalty off for the raid;
///   - adds up the damage my character really deals to it, which is what gets reported;
///   - keeps the local copy's health in step with the server's boss.
///
/// The modifiers are added through the game's ModifierSystem under the source name "Guild Raid". The game
/// never writes modifiers to the save. They run on a lease renewed by the server's answers: when the lease
/// lapses, or the game starts replaying offline time, the combat action's own tick removes them on whichever
/// thread it runs on (see PartyBoost for why).
///
/// Everything else is main thread only, with a game from ModEntry.CurrentGame().
/// </summary>
internal sealed class RaidBoss
{
    private const double LeaseSeconds = 20;
    private const int MaxLocalHealth = 2_000_000_000;

    private sealed class Source : INamedObject
    {
        public ILocalizedString DisplayName { get; } = new LocalizedString("Guild Raid");
    }

    private readonly Source _source = new();
    private Game? _game;
    private CombatEntity? _combat;
    private ModifierSystem? _modifiers;
    private bool _modified;
    private string _enemyId = "";
    private long _serverMaxHp;
    private long _dealt;
    private DateTime _leaseUntilUtc;
    private DateTime _startedUtc;

    /// <summary>True from <see cref="Start"/> until <see cref="End"/>.</summary>
    public bool Active { get; private set; }

    /// <summary>My character died in this raid. It stays true: the dead stay and watch.</summary>
    public bool Dead { get; private set; }

    /// <summary>
    /// A monster the party can take on: a random one of those whose combat level is at most
    /// <paramref name="maxLevel"/> (the weakest fighter's) and at least half of the strongest such monster's.
    /// A monster far above a fighter cannot be hit by them at all. When every monster is above
    /// <paramref name="maxLevel"/>, the weakest monster is the boss. Null if the game has no monsters.
    /// With a <paramref name="seed"/> the pick is not random: the same seed and level give the same monster
    /// every time, in every player's game (as long as their games have the same monsters).
    /// </summary>
    public static BossPick? Pick(Game game, long maxLevel, string? seed = null)
    {
        CombatEntity? combat = CombatAccess.Find(game);
        if (combat == null) return null;
        List<(CombatArea Area, Enemy Enemy, int Level)> all = combat.Areas.ActiveAreas.Keys.OfType<CombatArea>()
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .SelectMany(a => a.Enemies.Select(e => (Area: a, Enemy: e, Level: e.CombatLevel)))
            .GroupBy(c => c.Enemy.Id).Select(g => g.First())
            .OrderBy(c => c.Enemy.Id, StringComparer.Ordinal).ToList();
        if (all.Count == 0) return null;
        List<(CombatArea Area, Enemy Enemy, int Level)> fit = all.Where(c => c.Level <= maxLevel).ToList();
        (CombatArea Area, Enemy Enemy, int Level) pick;
        if (fit.Count == 0)
        {
            pick = all.OrderBy(c => c.Level).First();
        }
        else
        {
            int top = fit.Max(c => c.Level);
            List<(CombatArea Area, Enemy Enemy, int Level)> band = fit.Where(c => c.Level * 2 >= top).ToList();
            pick = band[seed == null ? Random.Shared.Next(band.Count) : (int)(Hash(seed) % (uint)band.Count)];
        }
        string name = pick.Enemy.DisplayName.Message;
        return new BossPick(pick.Enemy.Id, pick.Area.Id, name.Length > 60 ? name.Substring(0, 60) : name);
    }

    /// <summary>FNV-1a. string.GetHashCode differs between runs of the game, so it cannot be used for this.</summary>
    private static uint Hash(string text)
    {
        uint hash = 2166136261;
        foreach (char c in text) hash = unchecked((hash ^ c) * 16777619);
        return hash;
    }

    /// <summary>The combat level of a monster in this game, or 0 when the game does not have it.</summary>
    public static int LevelOf(Game game, string enemyId, string areaId) => Locate(game, enemyId, areaId, out _)?.CombatLevel ?? 0;

    /// <summary>The boss as this game knows it (for its picture and name), or null.</summary>
    public static Enemy? Find(Game game, string enemyId, string areaId) => Locate(game, enemyId, areaId, out _);

    private static Enemy? Locate(Game game, string enemyId, string areaId, out CombatArea? area)
    {
        area = null;
        CombatEntity? combat = CombatAccess.Find(game);
        if (combat == null) return null;
        // Prefer the area the leader's game named; the same monster can live in more than one.
        foreach (bool exact in new[] { true, false })
        {
            foreach (CombatArea candidate in combat.Areas.ActiveAreas.Keys.OfType<CombatArea>())
            {
                if (exact != (candidate.Id == areaId)) continue;
                Enemy? enemy = candidate.Enemies.FirstOrDefault(e => e.Id == enemyId);
                if (enemy == null) continue;
                area = candidate;
                return enemy;
            }
        }
        return null;
    }

    /// <summary>
    /// Starts my fight against the boss. <paramref name="serverMaxHp"/> and <paramref name="bossLevel"/> are
    /// the server's. Returns null on success, otherwise why the fight could not start.
    /// </summary>
    public string? Start(Game game, string enemyId, string areaId, long serverMaxHp, long bossLevel)
    {
        End(game, stopFight: false);
        CombatEntity? combat = CombatAccess.Find(game);
        Enemy? enemy = Locate(game, enemyId, areaId, out CombatArea? area);
        if (combat == null || enemy == null || area == null) return "Your game does not have this raid's boss.";

        _game = game;
        _combat = combat;
        _enemyId = enemyId;
        _serverMaxHp = Math.Max(1, serverMaxHp);
        _dealt = 0;
        Dead = false;
        _startedUtc = DateTime.UtcNow;
        _leaseUntilUtc = _startedUtc.AddSeconds(LeaseSeconds);

        AddModifiers(game, enemy, bossLevel);
        combat.Enemy.Health.Damaged += OnEnemyDamaged;
        combat.Action.PlayerDied += OnPlayerDied;
        combat.Action.Ticked += OnTicked;
        Active = true;
        try
        {
            // Starts combat, or swaps straight to the boss when already fighting something else. The game's
            // select call checks no unlock rules, so every fighter can face the boss.
            combat.Areas.SelectEnemy(area, enemy);
        }
        catch (Exception e)
        {
            ModEntry.Log("Raid boss could not be started: " + e);
            End(game, stopFight: false);
            return "The game refused to start the raid fight.";
        }
        if (!combat.Action.IsStarted)
        {
            End(game, stopFight: false);
            return "The game could not start the raid fight.";
        }
        ModEntry.Log("Raid fight started against " + enemyId + " (monster level " + enemy.CombatLevel + ", my level " + CombatAccess.Level(combat)
            + ", boss level " + bossLevel + ", health " + serverMaxHp + ")" + (_modified ? "" : " (boss not scaled)"));
        return null;
    }

    /// <summary>
    /// More health so the local copy lasts as long as the server's boss, damage in line with the boss's level,
    /// and no item lost on death. If the game refuses the set, less is tried: the fight still works without
    /// them, because health is mirrored as a share of whatever the local copy has.
    /// </summary>
    private void AddModifiers(Game game, Enemy enemy, long bossLevel)
    {
        const string enemyContext = "\"Component\":{\"Entity\":\"MelvorBase:Combat\",\"Component\":\"Enemy\"}";
        const string actionContext = "\"Component\":{\"Entity\":\"MelvorBase:Combat\",\"Component\":\"Action\"}";
        long health = Math.Min(_serverMaxHp, MaxLocalHealth) - enemy.BaseMaxHitpoints;
        double damage = Math.Clamp(bossLevel / (double)Math.Max(1, enemy.CombatLevel), 0.25, 4.0) - 1.0;

        string healthEntry = Entry("MelvorBase:Character", "FlatMaxHitpoints", enemyContext, Math.Max(0, health));
        string damageEntry = Entry("MelvorBase:Character", "PercentDamageDealt", enemyContext, damage);
        string penaltyEntry = Entry("MelvorBase:CombatAction", "NoDeathPenalty", actionContext, 1);
        var attempts = new[]
        {
            new[] { healthEntry, damageEntry, penaltyEntry },
            new[] { healthEntry, penaltyEntry },
            new[] { healthEntry },
        };

        _modified = false;
        try
        {
            _modifiers = GameAccess.Modifiers(game);
        }
        catch (Exception)
        {
            _modifiers = null;
        }
        if (_modifiers == null) return;
        foreach (string[] entries in attempts)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse("{\"Global\":[],\"Component\":[" + string.Join(",", entries) + "]}");
                _modifiers.Remove(_source);
                _modifiers.Add(_source, new ModifierValues(game.Data, doc.RootElement));
                _modified = true;
                return;
            }
            catch (Exception e)
            {
                ModEntry.Log("Raid boss modifiers refused (" + entries.Length + " entries): " + e.Message);
            }
        }
    }

    private static string Entry(string statsType, string stat, string context, double value) =>
        "{\"Stat\":{\"StatsType\":\"" + statsType + "\",\"Name\":\"" + stat + "\"},\"LocalContext\":{" + context + "},\"Value\":"
        + value.ToString(CultureInfo.InvariantCulture) + "}";

    private bool BossUp => _combat != null && _combat.Enemy.Enemy?.Id == _enemyId;

    /// <summary>How much local health stands for one point of the server's boss.</summary>
    private double Scale => _combat == null ? 1 : Math.Max(1, _combat.Enemy.Health.Max) / (double)_serverMaxHp;

    /// <summary>
    /// The damage my character dealt to the boss since the last call, in the server's health points. Call it
    /// when a report is sent; if the report fails, hand the amount back with <see cref="GiveBack"/>.
    /// </summary>
    public long TakeDealt()
    {
        if (!Active || _dealt <= 0) return 0;
        long server = (long)Math.Floor(_dealt / Scale);
        _dealt -= (long)Math.Round(server * Scale);
        if (_dealt < 0) _dealt = 0;
        return server;
    }

    public void GiveBack(long serverDamage)
    {
        if (Active && serverDamage > 0) _dealt += (long)Math.Round(serverDamage * Scale);
    }

    /// <summary>My health for the report: 0 once dead.</summary>
    public (int Hp, int MaxHp) Health()
    {
        if (_combat == null) return (0, 1);
        int max = Math.Max(1, _combat.Player.Health.Max);
        return (Dead ? 0 : Math.Clamp(_combat.Player.Health.Current, 0, max), max);
    }

    /// <summary>
    /// The server answered: renew the lease and bring the local copy's health in step with the real boss,
    /// less what I dealt since my last report. The local copy is never put at zero from here; it only dies
    /// from my own hits, and then the game respawns it and the next answer sets its health again.
    /// </summary>
    public void Mirror(Game game, long serverHp)
    {
        if (!Active || !ReferenceEquals(game, _game) || _combat == null) return;
        _leaseUntilUtc = DateTime.UtcNow.AddSeconds(LeaseSeconds);
        if (!BossUp || _combat.Action.State != CombatActionState.Fighting) return;
        try
        {
            int max = Math.Max(1, _combat.Enemy.Health.Max);
            long wanted = (long)Math.Round(Math.Max(0, serverHp) * Scale) - _dealt;
            _combat.Enemy.Health.Set((int)Math.Clamp(wanted, 1, max));
        }
        catch (Exception e)
        {
            ModEntry.Log("Raid boss health could not be set: " + e.Message);
        }
    }

    /// <summary>
    /// True when my character is no longer fighting the boss although alive: the player stopped combat, or
    /// picked another enemy or another action. That counts as leaving the raid.
    /// </summary>
    public bool Abandoned(Game game)
    {
        if (!Active || Dead || !ReferenceEquals(game, _game) || _combat == null) return false;
        if ((DateTime.UtcNow - _startedUtc).TotalSeconds < 3) return false;
        return !_combat.Action.IsStarted || _combat.Areas.SelectedEnemy?.Id != _enemyId;
    }

    /// <summary>Takes the raid out of the game again. With <paramref name="stopFight"/>, combat against the boss stops too.</summary>
    public void End(Game? game, bool stopFight)
    {
        if (!Active && !_modified) return;
        CombatEntity? combat = _combat;
        if (combat != null)
        {
            combat.Enemy.Health.Damaged -= OnEnemyDamaged;
            combat.Action.PlayerDied -= OnPlayerDied;
            combat.Action.Ticked -= OnTicked;
        }
        RemoveModifiers();
        bool same = game != null && ReferenceEquals(game, _game);
        if (stopFight && same && combat != null && combat.Action.IsStarted && combat.Areas.SelectedEnemy?.Id == _enemyId)
        {
            try
            {
                combat.Action.TryStop();
            }
            catch (Exception e)
            {
                ModEntry.Log("Raid fight could not be stopped: " + e.Message);
            }
        }
        Active = false;
        _combat = null;
        _game = null;
        _dealt = 0;
    }

    private void RemoveModifiers()
    {
        if (!_modified) return;
        _modified = false;
        try
        {
            _modifiers?.Remove(_source);
        }
        catch (Exception e)
        {
            ModEntry.Log("Raid boss modifiers could not be removed: " + e.Message);
        }
    }

    /// <summary>Only damage from my own character counts; damage with no attacker (shared fights) does not.</summary>
    private void OnEnemyDamaged(object? sender, HealthDamagedEventArgs e)
    {
        if (!Active || _combat == null || !BossUp) return;
        if (_game?.Flags.IsOffline ?? true) return;
        if (ReferenceEquals(e.SourceCharacter, _combat.Player) && e.Amount > 0) _dealt += e.Amount;
    }

    private void OnPlayerDied(object? sender, PlayerDiedEventArgs e)
    {
        if (Active) Dead = true;
    }

    /// <summary>
    /// Runs inside the game's tick: the main thread in normal play, a background thread while the game
    /// replays missed time. Only ever removes the modifiers.
    /// </summary>
    private void OnTicked(object? sender, ActionTickedEventArgs e)
    {
        if (!_modified) return;
        bool offline = _game?.Flags.IsOffline ?? true;
        if (offline || DateTime.UtcNow > _leaseUntilUtc) RemoveModifiers();
    }
}
