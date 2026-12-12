using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using Godot;
using Melvor2.Chat.GameState;

namespace Melvor2.Chat.Guilds;

/// <summary>One thing that happened in my guilds: a sale, a new member, a location's bonus starting.</summary>
/// <remarks>
/// Title and Detail are the two lines of a notification ("Sold 5 Coal to Bob", "+500 gold"). The summary
/// window lists the same thing under Section and Category as: Gain (with GainIcon), Icon and Row, then Note.
/// </remarks>
internal sealed record NewsItem(string Section, string Category, Texture2D? Icon, string Title, string Detail,
    string Row, string Note = "", string Gain = "", Texture2D? GainIcon = null, bool Good = true);

/// <summary>
/// Works out what is new in my guilds and hands it on as notifications.
///
///   - What happened while I was away is gathered at the start of a session and raised once, as
///     <see cref="Summary"/>, a few seconds after the save is loaded and the guild server has answered.
///   - What happens after that is raised one at a time, as <see cref="Happened"/>.
///
/// "New" is judged against what this PC saw last, kept in mod-data\guild-news.json: the members of each guild
/// and when each Guild Grounds location's bonus ends. A guild seen for the first time only sets that starting
/// point. Marketplace news needs no memory: it is whatever the market applies to the bank.
///
/// To add another kind of news: work out the difference in <see cref="Check"/> (or subscribe to an event in
/// the constructor) and call <see cref="Add"/>. Both the summary and the live notifications then show it.
/// </summary>
internal sealed class GuildNews
{
    public const string Market = "Marketplace";
    public const string Members = "New members";
    public const string Grounds = "Guild Grounds";

    /// <summary>The order sections appear in the summary.</summary>
    public static readonly IReadOnlyList<string> Sections = new[] { Market, Members, Grounds };

    /// <summary>After the save is loaded and the server has answered, wait at least this long for the rest.</summary>
    private const double MinWait = 3;

    /// <summary>...and at most this long, if the grounds or a marketplace claim never arrive.</summary>
    private const double MaxWait = 15;

    private static readonly string s_dir = Path.Combine(OS.GetUserDataDir(), "mod-data");
    private static readonly string s_file = Path.Combine(s_dir, "guild-news.json");

    private sealed class Seen
    {
        public HashSet<string> Members = new();
        public bool MembersKnown;
        public Dictionary<string, long> Places = new();
        public bool PlacesKnown;
    }

    private readonly GuildService _guilds;
    private readonly MarketService _market;
    private readonly GroundsService _grounds;
    private readonly Dictionary<string, Seen> _seen = new();
    private readonly List<NewsItem> _waiting = new();
    private bool _summarised;
    private double _waited;

    /// <summary>Once a session: everything that happened while I was away. Never raised with an empty list.</summary>
    public event Action<IReadOnlyList<NewsItem>>? Summary;

    /// <summary>Something that happened just now, after the summary.</summary>
    public event Action<NewsItem>? Happened;

    public GuildNews(GuildService guilds, MarketService market, GroundsService grounds)
    {
        _guilds = guilds;
        _market = market;
        _grounds = grounds;
        Load();
        guilds.Synced += _ => Check();
        grounds.Changed += Check;
        market.Applied += OnClaim;
    }

    private bool On => !_guilds.Mine.IsOff(Features.Notices);

    private void Add(NewsItem item)
    {
        // Switched off: nothing is shown now and nothing is saved up for later.
        if (!On) return;
        if (_summarised) Happened?.Invoke(item);
        else _waiting.Add(item);
    }

    /// <summary>
    /// Main thread, a couple of times a second. <paramref name="game"/> is null when the game must not be
    /// touched; <paramref name="uiReady"/> is true once the game's own screen is there to show things on.
    /// </summary>
    public void Tick(double delta, Game? game, bool uiReady)
    {
        if (_summarised || game == null || !uiReady || !_guilds.Enabled || _guilds.LastSyncUtc == default) return;
        _waited += delta;
        if (_waited < MinWait) return;
        // The locations arrive in their own request, and marketplace claims take a moment to reach the bank.
        bool settled = !_market.HasClaims && _guilds.Guilds.All(g => _grounds.Tiers.ContainsKey(g.Id));
        if (!settled && _waited < MaxWait) return;

        _summarised = true;
        if (_waiting.Count == 0 || !On) return;
        var items = _waiting.ToList();
        _waiting.Clear();
        Summary?.Invoke(items);
    }

    // ---- marketplace ----

    private void OnClaim(MarketClaim claim, Item? item)
    {
        int qty = (int)Math.Clamp(claim.Qty, 0, int.MaxValue);
        string what = qty.ToString("N0") + " " + (item == null ? claim.Item : BankAccess.Name(item, qty));
        Texture2D? icon = item?.Icon;
        Game? game = ModEntry.CurrentGame();
        Texture2D? coin = game == null ? null : BankAccess.Gold(game)?.Icon;
        string gold = claim.Gold.ToString("N0");
        switch (claim.Kind)
        {
            case "payout":
                Add(new NewsItem(Market, "Items Sold", icon, "Sold " + what + " to " + claim.Other, "+" + gold + " gold",
                    what, "to " + claim.Other, "+" + gold, coin));
                break;
            case "purchase":
                // "Buy now" is something I just did myself; an offer of mine that the seller accepted is news.
                if (!_market.WasBuyNow(claim.Id))
                {
                    Add(new NewsItem(Market, "Offers Accepted", icon, "Bought " + what + " from " + claim.Other, "-" + gold + " gold",
                        what, "from " + claim.Other, "-" + gold, coin, Good: false));
                }
                break;
            case "return":
                // Cancelling is my own doing too; the others happen to me.
                if (claim.Reason is "expired" or "left_guild" or "guild_disbanded" or "unsold" or "market_closed")
                {
                    string why = claim.Reason switch
                    {
                        "expired" => "Not sold in 14 days",
                        "left_guild" => "You left that guild",
                        "guild_disbanded" => "The guild was disbanded",
                        "market_closed" => "The marketplace was closed",
                        _ => "The buyer could not pay",
                    };
                    Add(new NewsItem(Market, "Items Returned", icon, what + " came back unsold", why, what, why));
                }
                break;
        }
    }

    // ---- members and locations ----

    private void Check()
    {
        if (!_guilds.Enabled) return;
        bool changed = false;
        foreach (GuildInfo guild in _guilds.Guilds)
        {
            if (!_seen.TryGetValue(guild.Id, out Seen? seen)) _seen[guild.Id] = seen = new Seen();

            if (_guilds.Members.TryGetValue(guild.Id, out List<MemberInfo>? members) && members.Count > 0)
            {
                foreach (MemberInfo member in members)
                {
                    if (!seen.Members.Add(member.Id)) continue;
                    changed = true;
                    if (seen.MembersKnown && member.Id != _guilds.SteamId)
                    {
                        Add(new NewsItem(Members, guild.Name, Icons.Game("res://Assets/Icons/friends.png"),
                            member.Name + " joined " + guild.Name, "New guild member", member.Name, "joined"));
                    }
                }
                // Someone who left and comes back is new again.
                changed |= seen.Members.RemoveWhere(id => members.All(m => m.Id != id)) > 0;
                changed |= !seen.MembersKnown;
                seen.MembersKnown = true;
            }

            if (_grounds.Tiers.TryGetValue(guild.Id, out List<GroundsTier>? tiers))
            {
                bool tell = seen.PlacesKnown && _guilds.FeatureOn(guild.Id, Features.Grounds);
                foreach (GroundsLocation place in tiers.SelectMany(t => t.Locations))
                {
                    long until = place.Done ? place.Until : 0;
                    long had = seen.Places.GetValueOrDefault(place.Id);
                    if (seen.Places.ContainsKey(place.Id) && until == had) continue;
                    seen.Places[place.Id] = until;
                    changed = true;
                    if (!tell || until <= had) continue;
                    // Still running when it was extended: the guild renewed it. Otherwise it is newly finished.
                    bool renewed = had > _guilds.ServerNow;
                    string bonus = place.BonusText.Length > 0 ? place.BonusText : "Bonus active";
                    Add(new NewsItem(Grounds, guild.Name + (renewed ? ": Renewed" : ": Unlocked"), null,
                        guild.Name + (renewed ? " renewed " : " unlocked ") + place.Name, bonus, place.Name, bonus));
                }
                changed |= !seen.PlacesKnown;
                seen.PlacesKnown = true;
            }
        }

        // Guilds I am no longer in start from nothing if I ever return. Only once my guilds are known.
        if (_guilds.Guilds.Count > 0)
        {
            foreach (string gone in _seen.Keys.Where(id => _guilds.Find(id) == null).ToList())
            {
                _seen.Remove(gone);
                changed = true;
            }
        }
        if (changed) Save();
    }

    // ---- what this PC saw last ----

    private void Load()
    {
        try
        {
            if (!File.Exists(s_file)) return;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(s_file));
            if (doc.RootElement.Child("guilds") is not JsonElement guilds) return;
            foreach (JsonProperty guild in guilds.EnumerateObject())
            {
                var seen = new Seen();
                if (guild.Value.TryGetProperty("members", out JsonElement members) && members.ValueKind == JsonValueKind.Array)
                {
                    seen.MembersKnown = true;
                    foreach (JsonElement id in members.EnumerateArray())
                    {
                        if (id.ValueKind == JsonValueKind.String) seen.Members.Add(id.GetString() ?? "");
                    }
                }
                if (guild.Value.Child("places") is JsonElement places)
                {
                    seen.PlacesKnown = true;
                    foreach (JsonProperty place in places.EnumerateObject())
                    {
                        if (place.Value.ValueKind == JsonValueKind.Number && place.Value.TryGetInt64(out long until)) seen.Places[place.Name] = until;
                    }
                }
                _seen[guild.Name] = seen;
            }
        }
        catch (Exception e)
        {
            // Unreadable: every guild sets a new starting point, so nothing old is announced.
            _seen.Clear();
            ModEntry.Log("Could not read the guild news file: " + e.Message);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(s_dir);
            string json = Json.Obj(w =>
            {
                w.WriteStartObject("guilds");
                foreach ((string id, Seen seen) in _seen)
                {
                    w.WriteStartObject(id);
                    if (seen.MembersKnown)
                    {
                        w.WriteStartArray("members");
                        foreach (string member in seen.Members) w.WriteStringValue(member);
                        w.WriteEndArray();
                    }
                    if (seen.PlacesKnown)
                    {
                        w.WriteStartObject("places");
                        foreach ((string place, long until) in seen.Places) w.WriteNumber(place, until);
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            });
            string temp = s_file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, s_file, overwrite: true);
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not write the guild news file: " + e.Message);
        }
    }
}

/// <summary>
/// Notices when a guild mate starts doing what I am doing, for the big "joined you" notification. Mates who
/// were already on the action when I started it are the ones I joined, and are not announced. However many
/// join, and however often they come and go, at most one announcement is made every <see cref="QuietSeconds"/>.
/// A mate who stops (or goes offline) is reported every time, through <see cref="Left"/>; when I am the one
/// who stops or switches, nobody is.
/// </summary>
internal sealed class JoinWatch
{
    public const double QuietSeconds = 300;

    /// <summary>The mates on my action, by id, with their names.</summary>
    private readonly Dictionary<string, string> _known = new();
    private string _key = "";
    private DateTime _changedAt;
    private bool _settled;
    private DateTime _quietUntil;

    /// <summary>The mates who just joined, and what we are now doing together.</summary>
    public event Action<IReadOnlyList<MemberInfo>, ActivityInfo>? Joined;

    /// <summary>The name of a mate who is no longer doing what I am doing, and what that is.</summary>
    public event Action<string, string, ActivityInfo>? Left;

    public void Clear()
    {
        _key = "";
        _known.Clear();
    }

    /// <param name="mates">The online guild mates on exactly my action, as of the last sync.</param>
    /// <param name="lastSync">When that sync finished (UTC).</param>
    public void Update(ActivityInfo? activity, IReadOnlyList<MemberInfo> mates, DateTime lastSync)
    {
        if (activity == null)
        {
            Clear();
            return;
        }
        if (activity.Key != _key)
        {
            _key = activity.Key;
            _known.Clear();
            _changedAt = DateTime.UtcNow;
            _settled = false;
        }
        if (!_settled)
        {
            // Until a sync from after I started has arrived, whoever is on this action was there before me.
            foreach (MemberInfo mate in mates) _known[mate.Id] = mate.Name;
            if (lastSync > _changedAt) _settled = true;
            return;
        }

        List<MemberInfo> fresh = mates.Where(m => !_known.ContainsKey(m.Id)).ToList();
        foreach ((string id, string name) in _known.Where(k => mates.All(m => m.Id != k.Key)).ToList())
        {
            _known.Remove(id);
            Left?.Invoke(id, name, activity);
        }
        if (fresh.Count == 0) return;
        foreach (MemberInfo mate in fresh) _known[mate.Id] = mate.Name;

        DateTime now = DateTime.UtcNow;
        if (now < _quietUntil) return;
        _quietUntil = now.AddSeconds(QuietSeconds);
        Joined?.Invoke(fresh, activity);
    }
}
