using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Components.Equipment;
using GamesByMalcs.Melvor2.Data.Items;
using Godot;
using Melvor2.Chat.GameState;

namespace Melvor2.Chat.Guilds;

internal sealed record StoredItem(string Item, long Qty);

/// <summary>One building of a guild's Shared Storage, as the server describes it.</summary>
internal sealed record StoreView(string Id, string Name, int Level, string Text, bool HoldsGold, bool Unlocked, List<StoredItem> Items, long Gold);

internal sealed record StorageLogLine(string Store, string PlayerId, string Name, bool Take, string Item, long Qty, long Gold);

internal sealed record StorageView(int Level, bool Off, List<StoreView> Stores, List<StorageLogLine> Log, int MaxKinds);

/// <summary>
/// Shared Storage: buildings (Granary, Armory, Treasury) that hold items and gold for the whole guild, each
/// opening at a guild level.
///
/// The server is the ledger and cannot see anyone's bank, exactly as with the marketplace:
///   - Putting in: take the items (or gold) out of the bank and save, note it in a local journal, then tell
///     the server. A clear "no" puts them back; no answer sends the same request again later, and its id
///     makes the server count it once.
///   - Taking out: the server takes it off the building and hands back a claim, which
///     <see cref="MarketService"/> applies to the bank and confirms like everything else it holds for me.
/// </summary>
internal sealed class StorageService
{
    public const string Granary = "granary";
    public const string Armory = "armory";
    public const string Treasury = "treasury";

    private static readonly string s_dir = Path.Combine(OS.GetUserDataDir(), "mod-data");
    private static readonly string s_file = Path.Combine(s_dir, "storage-journal.json");

    /// <summary>Items or gold already taken out of the bank for a deposit the server has not confirmed yet.</summary>
    private sealed class PendingPut
    {
        public string Nonce = "";
        public string GuildId = "";
        public string Store = "";
        public string Item = ""; // Empty for gold.
        public long Qty;
        public bool Refund;      // The server said no: put it back.
        public bool InFlight;
        public DateTime RetryAt;
    }

    private readonly GuildService _guilds;
    private readonly MarketService _market;
    private readonly List<PendingPut> _pending = new();
    private readonly Dictionary<string, long> _loadedRev = new();
    private readonly Dictionary<string, long> _serverRev = new();
    private readonly HashSet<string> _loading = new();

    public Dictionary<string, StorageView> Views { get; } = new();

    /// <summary>Guilds whose server answered that it has no Shared Storage (an older server).</summary>
    public HashSet<string> Missing { get; } = new();

    /// <summary>True while a request the player started is on its way, so buttons can be disabled.</summary>
    public bool Busy { get; private set; }

    public event Action? Changed;
    public event Action<string>? Notice;

    public StorageService(GuildService guilds, MarketService market)
    {
        _guilds = guilds;
        _market = market;
        guilds.Synced += body =>
        {
            foreach (JsonElement guild in body.Items("guilds")) _serverRev[guild.Str("id")] = guild.Long("storageRev");
        };
        LoadJournal();
    }

    /// <summary>
    /// The building an item belongs in, or null when Shared Storage does not take it: food in the Granary,
    /// rings and amulets in the Treasury, everything else that can be equipped in the Armory.
    /// </summary>
    public static string? StoreFor(Item item)
    {
        if (item.Capabilities.Contains<FoodCapability>()) return Granary;
        if (item.Capabilities.TryGet<EquipmentCapability>(out EquipmentCapability? gear) && gear != null)
        {
            string type = gear.Type.Id;
            return type.Contains("Ring", StringComparison.Ordinal) || type.Contains("Amulet", StringComparison.Ordinal)
                || type.Contains("Necklace", StringComparison.Ordinal) ? Treasury : Armory;
        }
        return null;
    }

    // ---- reading ----

    public bool NeedsLoad(string guildId) =>
        !_loadedRev.TryGetValue(guildId, out long loaded) || (_serverRev.TryGetValue(guildId, out long server) && server != loaded);

    public void Load(string guildId, bool force = false)
    {
        if (!_guilds.Enabled || _loading.Contains(guildId) || (!force && !NeedsLoad(guildId))) return;
        _loading.Add(guildId);
        GuildApi.Get($"/guilds/{guildId}/storage", result =>
        {
            _loading.Remove(guildId);
            if (!result.Ok)
            {
                // A server from before Shared Storage has no such page.
                if (result.Status is 404 or 405 && result.ErrorCode != "guild_not_found")
                {
                    Missing.Add(guildId);
                    _loadedRev[guildId] = _serverRev.GetValueOrDefault(guildId);
                    Changed?.Invoke();
                }
                else if (result.Status != 403 && result.Status != 404) Notice?.Invoke(result.ErrorMessage);
                return;
            }
            Missing.Remove(guildId);
            long rev = result.Body.Long("rev");
            _loadedRev[guildId] = rev;
            if (!_serverRev.TryGetValue(guildId, out long known) || known < rev) _serverRev[guildId] = rev;
            Views[guildId] = new StorageView(
                (int)result.Body.Long("level", 1),
                result.Body.Child("off") is { ValueKind: JsonValueKind.True },
                result.Body.Items("stores").Select(s => new StoreView(s.Str("id"), s.Str("name"), (int)s.Long("level"), s.Str("text"),
                    s.Child("gold") is { ValueKind: JsonValueKind.True }, s.Child("unlocked") is { ValueKind: JsonValueKind.True },
                    s.Items("items").Select(i => new StoredItem(i.Str("item"), i.Long("qty"))).Where(i => i.Qty > 0).ToList(),
                    s.Long("goldHeld"))).ToList(),
                result.Body.Items("log").Select(l => new StorageLogLine(l.Str("store"), l.Str("playerId"), l.Str("name"),
                    l.Child("take") is { ValueKind: JsonValueKind.True }, l.Str("item"), l.Long("qty"), l.Long("gold"))).ToList(),
                (int)(result.Body.Child("rules")?.Long("maxKinds", 200) ?? 200));
            Changed?.Invoke();
        });
    }

    // ---- actions the player takes ----

    /// <summary>Takes the items out of the bank now and puts them in the building. Main thread, with the game.</summary>
    public void PutItem(Game game, string guildId, StoreView store, Item item, int qty)
    {
        BankItem? owned = BankAccess.Items(game).FirstOrDefault(i => i.Item == item);
        if (qty < 1 || owned == null || owned.Quantity < qty)
        {
            Notice?.Invoke("You do not have that many in your bank.");
            return;
        }
        if (owned.Locked)
        {
            Notice?.Invoke("This item is locked in your bank.");
            return;
        }
        string? error = BankAccess.Exchange(game, null, 0, item, qty, 0, 0);
        if (error != null)
        {
            Notice?.Invoke(error);
            return;
        }
        Start(game, guildId, store, item.Id, qty, "Putting " + qty.ToString("N0") + " " + BankAccess.Name(item, qty) + " in the " + store.Name + "...");
    }

    /// <summary>Takes the gold out of the bank now and puts it in the Treasury. Main thread, with the game.</summary>
    public void PutGold(Game game, string guildId, StoreView store, long gold)
    {
        if (gold < 1 || BankAccess.GoldBalance(game) < gold)
        {
            Notice?.Invoke("You do not have that much gold.");
            return;
        }
        string? error = BankAccess.Exchange(game, null, 0, null, 0, 0, gold);
        if (error != null)
        {
            Notice?.Invoke(error);
            return;
        }
        Start(game, guildId, store, "", gold, "Putting " + gold.ToString("N0") + " gold in the " + store.Name + "...");
    }

    private void Start(Game game, string guildId, StoreView store, string item, long qty, string notice)
    {
        // Saved and journalled before the server hears about it: from here on it is either stored or put
        // back, even if the game closes right now.
        BankAccess.SaveNow(game);
        var pending = new PendingPut { Nonce = Guid.NewGuid().ToString("N"), GuildId = guildId, Store = store.Id, Item = item, Qty = qty };
        _pending.Add(pending);
        SaveJournal();
        Notice?.Invoke(notice);
        Submit(pending);
    }

    private void Submit(PendingPut pending)
    {
        pending.InFlight = true;
        string body = Json.Obj(w =>
        {
            if (pending.Item.Length > 0)
            {
                w.WriteString("item", pending.Item);
                w.WriteNumber("qty", pending.Qty);
            }
            else w.WriteNumber("gold", pending.Qty);
            w.WriteString("nonce", pending.Nonce);
        });
        GuildApi.Post($"/guilds/{pending.GuildId}/storage/{pending.Store}/put", body, result =>
        {
            pending.InFlight = false;
            if (result.Ok)
            {
                _pending.Remove(pending);
                SaveJournal();
                Notice?.Invoke("Stored for the guild.");
                Load(pending.GuildId, force: true);
            }
            else if (result.Status is >= 400 and < 500 && result.Status != 429 && result.Status != 408)
            {
                // A clear "no" (locked, full, not allowed...): it goes back to the bank.
                pending.Refund = true;
                SaveJournal();
                Notice?.Invoke(result.ErrorMessage + " It is being returned to your bank.");
            }
            else
            {
                pending.RetryAt = DateTime.UtcNow.AddSeconds(30);
                Notice?.Invoke("Could not reach the guild server. Storing will be retried.");
            }
        });
    }

    /// <summary>Takes items out of a building. They reach the bank within a second or two.</summary>
    public void TakeItem(string guildId, StoreView store, string itemId, long qty) =>
        Take(guildId, store, w =>
        {
            w.WriteString("item", itemId);
            w.WriteNumber("qty", qty);
        });

    public void TakeGold(string guildId, StoreView store, long gold) => Take(guildId, store, w => w.WriteNumber("gold", gold));

    private void Take(string guildId, StoreView store, Action<Utf8JsonWriter> what)
    {
        string body = Json.Obj(w =>
        {
            what(w);
            w.WriteString("nonce", Guid.NewGuid().ToString("N"));
        });
        Busy = true;
        GuildApi.Post($"/guilds/{guildId}/storage/{store.Id}/take", body, result =>
        {
            Busy = false;
            // The claim also arrives with the next sync; handing it over now just makes it quicker.
            if (result.Ok && result.Body.Child("claim") is { ValueKind: JsonValueKind.Object } claim) _market.Take(claim);
            else if (!result.Ok) Notice?.Invoke(result.ErrorMessage);
            Load(guildId, force: true);
            Changed?.Invoke();
        });
    }

    // ---- putting things back ----

    /// <summary>Main thread, a couple of times a second. <paramref name="game"/> is null when the bank must not be touched.</summary>
    public void Tick(Game? game)
    {
        if (game == null || !_guilds.Enabled) return;
        DateTime now = DateTime.UtcNow;
        foreach (PendingPut pending in _pending.ToList())
        {
            if (pending.InFlight) continue;
            if (pending.Refund)
            {
                string? error;
                if (pending.Item.Length == 0) error = BankAccess.Exchange(game, null, 0, null, 0, pending.Qty, 0);
                else
                {
                    Item? item = BankAccess.FindItem(game, pending.Item);
                    error = item == null ? null : BankAccess.Exchange(game, item, (int)Math.Clamp(pending.Qty, 0, int.MaxValue), null, 0, 0, 0);
                }
                if (error != null) continue; // Bank full: try again on a later tick.
                BankAccess.SaveNow(game);
                _pending.Remove(pending);
                SaveJournal();
            }
            else if (now >= pending.RetryAt)
            {
                Submit(pending);
            }
        }
    }

    // ---- journal ----

    private void LoadJournal()
    {
        try
        {
            if (!File.Exists(s_file)) return;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(s_file));
            foreach (JsonElement p in doc.RootElement.Items("pending"))
            {
                _pending.Add(new PendingPut
                {
                    Nonce = p.Str("nonce"), GuildId = p.Str("guild"), Store = p.Str("store"), Item = p.Str("item"),
                    Qty = p.Long("qty"), Refund = p.Long("refund") == 1,
                });
            }
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not read the storage journal: " + e.Message);
        }
    }

    private void SaveJournal()
    {
        try
        {
            Directory.CreateDirectory(s_dir);
            string json = Json.Obj(w =>
            {
                w.WriteStartArray("pending");
                foreach (PendingPut p in _pending)
                {
                    w.WriteStartObject();
                    w.WriteString("nonce", p.Nonce);
                    w.WriteString("guild", p.GuildId);
                    w.WriteString("store", p.Store);
                    w.WriteString("item", p.Item);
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
            ModEntry.Log("Could not write the storage journal: " + e.Message);
        }
    }
}
