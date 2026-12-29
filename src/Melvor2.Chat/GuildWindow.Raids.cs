using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Combat;
using Godot;
using Melvor2.Chat.GameState;
using Melvor2.Chat.Guilds;

namespace Melvor2.Chat;

/// <summary>
/// The Raids tab of the Guild window:
///   - Raids: the week, the five levels with their rewards, the waiting areas that are
///     open, and the guild chest;
///   - Raid Stones: the crafting screen (pick a stone on the left, see what it costs and gives on the right),
///     and my stones with the Raid Stone slot of the loadout I am wearing;
///   - Guild Tablet: the round tablet with its 50 slots and the bonuses it gives the guild;
///   - Info: how the whole raid system works, with this guild server's own numbers;
///   - while I am in a raid: the waiting area, then the fight with one box per fighter.
/// </summary>
internal sealed partial class GuildWindow
{
    private enum RaidPage { Raids, Stones, Tablet, Info }

    /// <summary>Slots per row of the round Guild Tablet: 50 in all.</summary>
    private static readonly int[] s_tabletRows = { 4, 6, 8, 7, 7, 8, 6, 4 };

    private static readonly Color s_red = new(1f, 0.45f, 0.4f);

    private bool _raids;
    private Button _raidsButton = null!;
    private RaidPage _raidPage;
    private string? _recipeSkill;
    private string? _tabletStone;
    private string? _myStone;
    private double _sinceRaids;

    private void OpenRaidsTab()
    {
        _manage = false;
        _market = false;
        _grounds = false;
        _storage = false;
        _raids = true;
        _sinceRaids = 0;
        if (_guildId != null) ModEntry.Raids?.Load(_guildId, force: true);
        RebuildPage();
    }

    /// <summary>While the tab is showing, pick up what guild mates do: waiting areas opening, stones in the tablet.</summary>
    private void TickRaids(double delta)
    {
        if (!_raids || _guildId == null) return;
        _sinceRaids += delta;
        if (_sinceRaids < 2) return;
        _sinceRaids = 0;
        ModEntry.Raids?.Load(_guildId);
    }

    /// <summary>
    /// Opens the window on a guild's Raids tab, from a Raid Request. With a Raid Stone equipped it joins the
    /// waiting area; without one it opens the stone screen, since a stone is needed to raid.
    /// </summary>
    public void OpenRaid(string guildId, string? fightId)
    {
        if (!GodotObject.IsInstanceValid(_backdrop) || _service.Find(guildId) == null) return;
        if (!IsOpen) Open();
        _mode = Mode.Guild;
        Select(guildId, rebuild: false);
        RebuildLeft();

        RaidService? raid = ModEntry.Raids;
        Game? game = ModEntry.CurrentGame();
        _raidPage = RaidPage.Raids;
        if (raid != null && game != null && raid.Current == null)
        {
            if (raid.Equipped(game) == null)
            {
                _raidPage = RaidPage.Stones;
                _status.Text = "You need a Raid Stone in this loadout to join a raid. Create one here, or equip one you have.";
            }
            else if (fightId != null)
            {
                raid.Join(game, guildId, fightId);
            }
        }
        _raidsButton.SetPressedNoSignal(true);
        _backdrop.GetViewport()?.GuiReleaseFocus();
        OpenRaidsTab();
    }

    private void BuildRaids(GuildInfo guild)
    {
        RaidService? raid = ModEntry.Raids;
        Game? game = ModEntry.CurrentGame();
        if (raid == null || game == null)
        {
            _page.AddChild(Text("Raids are available while your save is loaded and the game is running."));
            return;
        }
        raid.Load(guild.Id);
        if (!raid.Views.TryGetValue(guild.Id, out RaidView? view))
        {
            _page.AddChild(Text("Loading..."));
            return;
        }

        // A raid I am in, or its result, takes the whole tab, whichever guild is selected.
        if (raid.Current != null)
        {
            BuildRaidFight(game, raid, raid.Current, view);
            return;
        }
        if (raid.Result != null)
        {
            BuildRaidResult(game, raid, raid.Result, view);
            return;
        }

        var pages = new HBoxContainer();
        pages.AddThemeConstantOverride("separation", 4);
        foreach ((RaidPage page, string name) in new[] { (RaidPage.Raids, "Raids"), (RaidPage.Stones, "Raid Stones"), (RaidPage.Tablet, "Guild Tablet"), (RaidPage.Info, "Info") })
        {
            RaidPage target = page;
            Button button = Action(name, _raidPage == page ? "TexturedActionButtonGreen8x" : "TexturedButton8x", () =>
            {
                _raidPage = target;
                RebuildMarket();
            });
            button.CustomMinimumSize = new Vector2(130, 32);
            pages.AddChild(button);
        }
        _page.AddChild(pages);

        switch (_raidPage)
        {
            case RaidPage.Stones:
                BuildStones(game, guild, raid, view);
                break;
            case RaidPage.Tablet:
                BuildTablet(game, guild, raid, view);
                break;
            case RaidPage.Info:
                BuildRaidInfo(game, view);
                break;
            default:
                BuildRaidList(game, guild, raid, view);
                break;
        }
    }

    // ---- words ----

    private static string StoneName(RaidView view, string skill) =>
        (view.Recipes.FirstOrDefault(r => r.Skill == skill)?.Name ?? skill) + " Raid Stone";

    private static string BonusText(RaidView view, string id, long value)
    {
        string name = view.BonusList.FirstOrDefault(b => b.Id == id)?.Name ?? id;
        bool less = id is "coopInterval" or "groundsNeed";
        return (less ? "-" : "+") + value + "% " + name;
    }

    private static string PlayerBonusText(string kind, long value) =>
        kind == "interval" ? "-" + value + "% interval" : "+" + value + "% XP";

    private static string StoneBonuses(RaidView view, RaidStone stone)
    {
        var parts = new List<string>();
        if (stone.L4Kind.Length > 0) parts.Add(PlayerBonusText(stone.L4Kind, stone.L4Value) + " while equipped");
        if (stone.L5Id.Length > 0) parts.Add(BonusText(view, stone.L5Id, stone.L5Value) + " for the guild while in the tablet");
        return parts.Count == 0 ? "No bonus yet: clear raid level 4 and level 5 with it." : string.Join(", ", parts);
    }

    private static Texture2D? StoneIcon(Game game, RaidView view, string skill)
    {
        RaidRecipe? recipe = view.Recipes.FirstOrDefault(r => r.Skill == skill);
        return recipe == null ? null : BankAccess.FindItem(game, recipe.Gem)?.Icon;
    }

    /// <summary>The colour of the gem a stone is made of: the ring every picture of that stone gets.</summary>
    private static Color GemColor(string gemId)
    {
        string gem = LocalId(gemId);
        if (gem.Contains("Topaz")) return new Color(1f, 0.72f, 0.2f);
        if (gem.Contains("Sapphire")) return new Color(0.3f, 0.55f, 1f);
        if (gem.Contains("Ruby")) return new Color(0.95f, 0.25f, 0.3f);
        if (gem.Contains("Emerald")) return new Color(0.25f, 0.85f, 0.45f);
        if (gem.Contains("Diamond")) return new Color(0.8f, 0.95f, 1f);
        if (gem.Contains("Jade")) return new Color(0.35f, 0.8f, 0.7f);
        return new Color(0.6f, 0.55f, 0.45f);
    }

    private static Color StoneColor(RaidView view, string skill)
    {
        RaidRecipe? recipe = view.Recipes.FirstOrDefault(r => r.Skill == skill);
        return GemColor(recipe?.Gem ?? "");
    }

    /// <summary>What goes inside a stone's ring: its skill's icon, or its gem where the skill has none.</summary>
    private static Texture2D? StoneFace(Game game, RaidView view, string skill) => StoneArt(skill) ?? Icons.Skill(skill) ?? StoneIcon(game, view, skill);

    /// <summary>The stone's own picture, built into the mod (Assets\stone_Skill.png), or null when there is none.</summary>
    private static Texture2D? StoneArt(string skill) =>
        skill.Length > 0 && skill.All(char.IsLetterOrDigit) ? Icons.Art("stone_" + skill + ".png") : null;

    /// <summary>
    /// A stone with its own picture already shows its gem and ore; what it lacks is its skill. This puts the
    /// skill's icon on a small dark disc in the bottom right corner of a picture of the given size.
    /// </summary>
    private static void AddSkillCorner(Control on, string skill, int size)
    {
        if (StoneArt(skill) == null || Icons.Skill(skill) is not Texture2D icon || size < 24) return;
        int corner = Math.Max(14, size * 4 / 9);
        var disc = new Panel { Size = new Vector2(corner, corner), Position = new Vector2(size - corner, size - corner), MouseFilter = Control.MouseFilterEnum.Ignore };
        disc.AddThemeStyleboxOverride("panel", Round(new Color(0.08f, 0.07f, 0.06f, 0.92f), new Color(0, 0, 0, 0.9f), corner / 2, 1));
        disc.AddChild(new TextureRect
        {
            Texture = icon,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Position = new Vector2(2, 2),
            Size = new Vector2(corner - 4, corner - 4),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        on.AddChild(disc);
    }

    /// <summary>
    /// The frame of a stone that can be clicked. With its own picture: a dark hollow that the stone sits in,
    /// ringed in white when picked. Without: the gem-coloured disc.
    /// </summary>
    private static StyleBoxFlat SlotLook(RaidView view, string skill, int size, bool picked)
    {
        StyleBoxFlat look;
        if (StoneArt(skill) != null)
        {
            look = Round(new Color(0, 0, 0, 0.35f), picked ? Colors.White : new Color(0, 0, 0, 0), size / 2, picked ? 3 : 1);
            look.ContentMarginLeft = look.ContentMarginTop = look.ContentMarginRight = look.ContentMarginBottom = 3;
        }
        else
        {
            look = StoneLook(StoneColor(view, skill), size, picked ? 4 : 3);
            if (picked) look.BorderColor = Colors.White;
        }
        return look;
    }

    /// <summary>The look of a stone: a dark round disc tinted with its gem's colour, ringed in that colour.</summary>
    private static StyleBoxFlat StoneLook(Color gem, int size, int ring)
    {
        StyleBoxFlat look = Round(gem.Darkened(0.78f), gem, size / 2, ring);
        int margin = ring + Math.Max(2, size / 9);
        look.ContentMarginLeft = look.ContentMarginTop = look.ContentMarginRight = look.ContentMarginBottom = margin;
        return look;
    }

    /// <summary>
    /// A Raid Stone as a picture: a round stone ringed in the colour of its gem, with its skill's icon on it.
    /// The gem's colour tells the six gems apart, the icon the stones made of the same gem.
    /// </summary>
    private static Control StoneBadge(Game game, RaidView view, string skill, int size)
    {
        if (StoneArt(skill) is Texture2D art)
        {
            var picture = new Control
            {
                CustomMinimumSize = new Vector2(size, size),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            picture.AddChild(new TextureRect
            {
                Texture = art,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                Size = new Vector2(size, size),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
            AddSkillCorner(picture, skill, size);
            return picture;
        }
        var badge = new PanelContainer
        {
            CustomMinimumSize = new Vector2(size, size),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        badge.AddThemeStyleboxOverride("panel", StoneLook(StoneColor(view, skill), size, size >= 36 ? 3 : 2));
        badge.AddChild(new TextureRect
        {
            Texture = StoneFace(game, view, skill),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        return badge;
    }

    private static string TimeLeft(long ms)
    {
        if (ms <= 0) return "now";
        long hours = ms / (60 * 60 * 1000);
        if (hours >= 48) return hours / 24 + " days";
        if (hours >= 2) return hours + " hours";
        return Math.Max(1, ms / 60000) + " minutes";
    }

    // ---- how it all works ----

    private void InfoSection(string title, params string[] lines)
    {
        _page.AddChild(new HSeparator());
        Label head = Short(title);
        head.AddThemeFontSizeOverride("font_size", 18);
        head.Modulate = new Color(0.95f, 0.8f, 0.4f);
        _page.AddChild(head);
        foreach (string line in lines)
        {
            Label bullet = Short("-");
            bullet.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            bullet.Modulate = s_dim;
            _page.AddChild(Row(bullet, Grow(Text(line))));
        }
    }

    /// <summary>
    /// The Info page: everything about raids in one place. The numbers (party size, levels, rewards, stone
    /// costs, bonuses) come from the guild server's answer, so they stay right when the server is retuned.
    /// </summary>
    private void BuildRaidInfo(Game game, RaidView view)
    {
        _page.AddChild(Text("Guild raids are boss fights you do together with your guild mates, every week, for gold, resources and lasting bonuses. "
            + "This page explains the whole system."));

        InfoSection("The short version",
            "Create a Raid Stone and equip it (Raid Stones page).",
            "Open a raid level (Raids page) and send a Raid Request to call your guild mates into the waiting area.",
            "The raid begins when the player who opened it clicks Start the raid. That needs at least " + view.MinParty + " players in the waiting area, the opener included.",
            "Everyone fights the same boss. Win with at least one fighter standing and everyone who stayed is rewarded.",
            "Each level rewards you once a week. Levels 4 and 5 put lasting bonuses on your stone.");

        InfoSection("Raid Stones",
            "You need a Raid Stone, equipped in the loadout you are wearing, to enter a raid. Without one you cannot open or join.",
            "A stone is made from one kind of gem and the same number of one kind of ore. The pair decides the stone's skill. There is a stone for every skill, "
                + "one for Combat (all combat skills) and one for passive activities (Farming and Ranching). The table at the bottom of this page lists them all.",
            "Rarer gems need fewer. Creating a stone takes the gems and ore out of your bank for good.",
            "Every stone has its own picture: the rock is its ore, the jewel and the glowing cracks are its gem, and the small icon in the corner is its skill.",
            "Your guild unlocks raids the moment any member creates its first stone.",
            "Every loadout has its own Raid Stone slot. Equip puts a stone into the slot of the loadout you are wearing now; switch loadout and the slot "
                + "of that loadout applies. The slot is on the Raid Stones page, not on the game's equipment screen: a stone is not a game item.",
            "A stone can earn two bonuses, each only once, and it keeps them for good: your bonus at raid level 4 and a guild bonus at raid level 5.",
            "Your bonus (" + view.PlayerBonus + "% XP or a " + view.PlayerBonus + "% shorter interval in the stone's skill) only applies while the stone is equipped in the loadout you are wearing.",
            "A stone that has both bonuses can still be used to raid. You can own several stones, and destroy ones you do not want.");

        InfoSection("The Guild Tablet",
            "A round tablet with " + view.TabletSlots + " slots, shared by the whole guild.",
            "A stone's guild bonus counts for every member, but only while the stone sits in the tablet.",
            "Bonuses of the same kind add up, to " + view.BonusCap + "% at most.",
            "A stone in the tablet gives its owner nothing and cannot be used to raid: it is either equipped or in the tablet.",
            "Any member can place their own stones in the tablet, and take their own stones out again at any time.",
            "The guild's owner and officers manage the tablet: they can take out anyone's stone. A stone taken out goes back to the player it belongs to.",
            "A regular member can only move the stones they placed themselves.",
            "If you leave the guild, your stones come out of its tablet and stay yours.");

        InfoSection("The week",
            "There are " + view.Levels.Count + " raid levels. You can be rewarded for each level once a week.",
            "The guild's week starts with its first raid and runs 7 days from then, over and over.",
            "After you have cleared a level you can still join it to help others. Helping gives you no reward and earns the guild no raid XP for you.");

        InfoSection("Starting a raid",
            "A raid needs at least " + view.MinParty + " players and holds " + view.MaxParty + ". It cannot be done alone.",
            "Click Open next to a level. That opens a waiting area, and your game picks the boss.",
            "Send Raid Request asks every guild mate who is online. They get a small window with a button that takes them to the waiting area, or to the "
                + "Raid Stones page if they have no stone equipped. It reaches them within about a minute.",
            "Only the player who opened the raid can start it, and only once at least " + view.MinParty + " players are in the waiting area. It never starts by itself.",
            "If the opener leaves the waiting area, the lead passes to the player who joined next.",
            "A waiting area nobody uses closes by itself after 10 minutes.");

        InfoSection("The fight",
            "The boss is a random monster that the weakest fighter in the party can take on: its combat level is never above theirs. It can change when the raid starts, to fit everyone who joined.",
            "When the raid starts, your character stops what it is doing and fights the boss in your own game, with all of your damage.",
            "Everyone's damage comes off one shared health bar, kept by the guild server. Your game reports your damage and health every couple of seconds.",
            "The boss's health is sized for the whole party: about as much as everyone together deals in the level's planned time (see the table below).",
            "The boss's strength follows the party's average combat level, raised by the level's percentage.",
            "The raid is won when the boss falls while at least one fighter is still standing.",
            "It is lost when every fighter has fallen or left, or when the fight drags on to 6 times its planned time. Losing costs nothing; try again.");

        InfoSection("Dying and leaving",
            "If you die you stay in the raid and watch. If the others win, you are rewarded like everyone else.",
            "Everyone in the raid is told when a fighter falls or leaves, and that fighter's box shows a skull and crossbones.",
            "The mod switches the game's death penalty off for the raid fight, so dying there should not cost you an item.",
            "Leaving gives no reward. All of these count as leaving: the Leave button, stopping combat, fighting something else, starting another action, "
                + "closing the game, and pausing or losing the connection for more than about 15 seconds.",
            "Once you have left a fight you cannot come back into it.");

        InfoSection("Rewards",
            "Gold on every level: a share of all the gold your character has earned in its lifetime. Every level also has a smallest and a largest amount.",
            "Level 3 adds resources from your stone's skill, worth as much as the gold, chosen from what you have unlocked. They wait in the guild chest "
                + "(Raids page and the top of the Marketplace) until you click Collect. The Combat and Passive stones give none.",
            "Level 4 adds your stone's own bonus: " + view.PlayerBonus + "% XP or a " + view.PlayerBonus + "% shorter interval in its skill.",
            "Level 5 adds a guild bonus to your stone, which only counts in the Guild Tablet. One bonus is picked for the guild each week; every stone that "
                + "clears level 5 that week gets that one.",
            "The gold is fixed when you enter the raid and arrives in your bank shortly after the win.");

        var levels = new GridContainer { Columns = 5, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        levels.AddThemeConstantOverride("h_separation", 16);
        levels.AddThemeConstantOverride("v_separation", 3);
        foreach (string head in new[] { "Level", "Gold", "At least / at most", "Boss", "Also" }) levels.AddChild(InfoCell(head, true));
        foreach (RaidLevel info in view.Levels)
        {
            levels.AddChild(InfoCell(info.Level.ToString(), false));
            levels.AddChild(InfoCell(info.Percent.ToString("0.##") + "% of gold earned", false));
            levels.AddChild(InfoCell(info.Floor.ToString("N0") + " / " + info.Ceil.ToString("N0"), false));
            levels.AddChild(InfoCell("about " + info.Seconds + " s" + (info.Mult > 1 ? ", +" + Math.Round((info.Mult - 1) * 100) + "%" : ""), false));
            levels.AddChild(InfoCell(info.Extra switch { "resources" => "Resources", "player" => "Stone bonus", "guild" => "Guild bonus", _ => "" }, false));
        }
        _page.AddChild(levels);

        InfoSection("Guild bonuses a stone can earn (level 5)",
            view.BonusList.Select(b => BonusText(view, b.Id, b.Value) + b.Id switch
            {
                "coopDps" => ": guild mates fighting the same enemy as you add more damage to your fight.",
                "coopXp" => ": more XP while a guild mate does the same action as you.",
                "coopInterval" => ": shorter actions while a guild mate does the same action as you, in the skills whose speed the mod can change.",
                "groundsNeed" => ": every Guild Grounds task needs less.",
                "raidDamage" => ": everyone's damage in the guild's raids counts for more.",
                "raidReward" => ": more gold from raids.",
                _ => ".",
            }).ToArray());

        InfoSection("Guild level",
            "The guild has one level, 1 to 99, shown on the guild's Members page. Every 5 levels raise the gold of every raid by 1%. This guild is level "
                + view.Level + ": +" + view.GoldBonus + "%.",
            "Every player rewarded for a raid earns the guild XP: more on higher raid levels (" + string.Join(", ", view.Levels.Select(l => l.Xp)) + " for levels "
                + string.Join(", ", view.Levels.Select(l => l.Level)) + "). Helpers, and players who left, earn the guild nothing.",
            "The guild also earns XP while members train or fight together: doing the same action as a guild mate who is online"
                + (view.TogetherXp > 0 && view.TogetherMinutes > 0
                    ? ". Each member earns " + view.TogetherXp + " XP " + (view.TogetherMinutes == 1 ? "a minute" : "every " + view.TogetherMinutes + " minutes")
                        + " for each guild mate on the same action" + (view.TogetherMates > 1 ? " (up to " + view.TogetherMates + ")" : "")
                        + ", so the more of you together, the faster the guild levels."
                    : ".")
                + " Playing alone earns none.",
            "The first 10 levels come quickly. After level 10 each level takes 8% more XP than the one before.");

        InfoSection("Gold earned",
            "The mod keeps its own count of the gold your character has earned: gold from combat, Firemaking and Slayer, from selling and burying items, and from quests.",
            "It starts from what the game has already counted for your character and grows as you play, also for what you earned while the game was closed.",
            "Gold the mod itself gives you does not count: marketplace sales, returned items and raid rewards.");

        InfoSection("Fair play",
            "The guild server cannot see anyone's game, so it limits what it accepts instead.",
            "Your damage in a raid is capped by what your equipment can do. When you enter, the mod works it out from the loadout you are wearing: your smallest "
                + "and largest hit and your attack speed, the same figures as on the game's stats panel. You do not need to fight anything first.",
            "It is worked out once, when you open or join. Put on the gear you will raid in before you enter; changing it afterwards does not raise your cap.",
            "A boss that falls faster than the party possibly could is not counted: nobody is rewarded and the level stays open for you.",
            "Gold earned can never go down and may only grow so fast from one raid to the next.",
            "Numbers that are turned down are recorded for the person who runs the server. Nobody is banned automatically.");

        InfoSection("Switching raids off",
            "A guild's owner can switch Guild Raids off for the whole guild (Owner tab, Features). You can switch them off for yourself under My features.",
            "Off means no raiding, no Raid Requests and no stone or tablet bonuses. Stones, the guild's level and rewards already earned are kept.",
            "Raid Requests and the fallen and left messages follow the Guild notifications switch under My features.");

        _page.AddChild(new HSeparator());
        Label stones = Short("All Raid Stones");
        stones.AddThemeFontSizeOverride("font_size", 18);
        stones.Modulate = new Color(0.95f, 0.8f, 0.4f);
        _page.AddChild(stones);
        var table = new GridContainer { Columns = 4, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        table.AddThemeConstantOverride("h_separation", 16);
        table.AddThemeConstantOverride("v_separation", 3);
        foreach (string head in new[] { "Stone", "Gem", "Ore", "Of each" }) table.AddChild(InfoCell(head, true));
        foreach (RaidRecipe recipe in view.Recipes)
        {
            Item? gem = BankAccess.FindItem(game, recipe.Gem);
            Item? ore = BankAccess.FindItem(game, recipe.Ore);
            table.AddChild(Row(StoneBadge(game, view, recipe.Skill, 26), InfoCell(recipe.Name, false)));
            table.AddChild(Row(IconRect(gem?.Icon, 20), InfoCell(gem == null ? LocalId(recipe.Gem) : BankAccess.Name(gem), false)));
            table.AddChild(Row(IconRect(ore?.Icon, 20), InfoCell(ore == null ? LocalId(recipe.Ore) : BankAccess.Name(ore), false)));
            table.AddChild(InfoCell(recipe.Qty.ToString("N0"), false));
        }
        _page.AddChild(table);
    }

    private static Label InfoCell(string text, bool head)
    {
        Label cell = Short(text);
        cell.AddThemeFontSizeOverride("font_size", 14);
        if (head) cell.Modulate = s_dim;
        return cell;
    }

    // ---- the list of raids ----

    private void BuildRaidList(Game game, GuildInfo guild, RaidService raid, RaidView view)
    {
        if (!view.Unlocked)
        {
            _page.AddChild(Text("Guild raids are locked. They unlock for the whole guild as soon as any member creates the guild's first Raid Stone."));
            Button make = Action("Create a Raid Stone", "TexturedActionButtonGreen8x", () =>
            {
                _raidPage = RaidPage.Stones;
                RebuildMarket();
            });
            make.CustomMinimumSize = new Vector2(220, 36);
            make.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            _page.AddChild(make);
            AddChest(game);
            return;
        }

        _page.AddChild(Text("Fight a boss together with " + (view.MinParty - 1) + " to " + (view.MaxParty - 1) + " guild mates. The boss is as strong as "
            + "everyone in the fight together, and it is won when it falls with at least one fighter standing. Each level rewards you once a week; "
            + "after that you can still help others. Leaving the fight, or stopping it, gives no reward."));

        _page.AddChild(Hint("Raid gold +" + view.GoldBonus + "% from the guild's level, " + view.Level + " (1% more every 5 levels)."
            + (view.WeekEnd > 0 ? " This week ends in " + TimeLeft(view.WeekEnd - _service.ServerNow) + "." : " The guild's week starts with its first raid.")
            + (view.Weekly.Length > 0 ? " This week's level 5 stone bonus: " + BonusText(view, view.Weekly, view.BonusList.FirstOrDefault(b => b.Id == view.Weekly)?.Value ?? 0) + "." : "")));

        RaidStone? stone = raid.Equipped(game);
        string loadout = RaidService.LoadoutName(game);
        Label slot = Text(stone == null
            ? "No Raid Stone in this loadout" + (loadout.Length > 0 ? " (" + loadout + ")" : "") + ". You need one to raid: equip or create one under Raid Stones."
            : "Raid Stone in this loadout" + (loadout.Length > 0 ? " (" + loadout + ")" : "") + ": " + StoneName(view, stone.Skill) + ". " + StoneBonuses(view, stone));
        slot.Modulate = stone == null ? s_red : s_green;
        _page.AddChild(Row(stone == null ? IconRect(null, 34) : StoneBadge(game, view, stone.Skill, 34), Grow(slot)));

        long lifetime = raid.LifetimeGold(game);
        long goldBonus = view.GoldBonus + view.Bonuses.GetValueOrDefault("raidReward");
        _page.AddChild(new HSeparator());
        var table = new GridContainer { Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        table.AddThemeConstantOverride("h_separation", 12);
        table.AddThemeConstantOverride("v_separation", 6);
        foreach (RaidLevel info in view.Levels)
        {
            bool cleared = view.Cleared.Contains(info.Level);
            long gold = Math.Clamp((long)Math.Floor(lifetime * info.Percent / 100.0 * (1 + goldBonus / 100.0)), info.Floor, Math.Max(info.Floor, info.Ceil));
            string extra = info.Extra switch
            {
                "resources" => " and resources for your stone's skill worth as much, in the guild chest",
                "player" => " and a bonus on your stone (" + view.PlayerBonus + "% XP or interval in its skill, once per stone)",
                "guild" => " and this week's guild bonus on your stone (once per stone)",
                _ => "",
            };
            Label name = Short("Level " + info.Level + (cleared ? "  (cleared)" : ""));
            name.AddThemeFontSizeOverride("font_size", 17);
            if (cleared) name.Modulate = s_green;
            table.AddChild(name);

            Label reward = Text(cleared
                ? "You had this week's reward. You can still help, without a reward."
                : gold.ToString("N0") + " gold (" + info.Percent.ToString("0.##") + "% of the gold you have earned)" + extra + "."
                  + (info.Mult > 1 ? " The boss is " + Math.Round((info.Mult - 1) * 100) + "% above your party." : ""));
            reward.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            if (cleared) reward.Modulate = s_dim;
            table.AddChild(reward);

            int number = info.Level;
            Button open = Action("Open", "TexturedActionButtonGreen8x", () => raid.Open(game, guild.Id, number));
            open.CustomMinimumSize = new Vector2(90, 30);
            open.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            open.Disabled = stone == null || raid.Busy;
            Tip(open, stone == null ? "Equip a Raid Stone first." : "Open a waiting area for this level. Your game picks the boss.");
            table.AddChild(open);
        }
        _page.AddChild(table);

        _page.AddChild(new HSeparator());
        _page.AddChild(Heading("Raids in this guild right now"));
        if (view.Fights.Count == 0) _page.AddChild(Text("Nobody is raiding. Open a level above, then send a Raid Request."));
        foreach (RaidFight fight in view.Fights)
        {
            string leader = fight.Fighters.FirstOrDefault(f => f.Id == fight.LeaderId)?.Name ?? "";
            Label line = Text("Level " + fight.Level + ": " + RaidService.WithBoss(game, fight).BossName + "   (" + fight.Fighters.Count(f => !f.Left) + " of " + view.MaxParty
                + (leader.Length > 0 ? ", opened by " + leader : "") + ")");
            if (fight.State == "waiting")
            {
                string id = fight.Id;
                Button join = Action(fight.Invited ? "Join (you are asked)" : "Join", "TexturedActionButtonGreen8x", () => raid.Join(game, guild.Id, id));
                join.CustomMinimumSize = new Vector2(150, 30);
                join.Disabled = stone == null || raid.Busy || fight.Fighters.Count >= view.MaxParty;
                Tip(join, stone == null ? "Equip a Raid Stone first." : "");
                _page.AddChild(Row(Grow(line), join));
            }
            else
            {
                Label going = Short("Fighting");
                going.Modulate = s_dim;
                _page.AddChild(Row(Grow(line), going));
            }
        }

        if (view.Bonuses.Count > 0)
        {
            _page.AddChild(new HSeparator());
            Label bonuses = Text("From the Guild Tablet: " + string.Join(", ", view.Bonuses.Select(b => BonusText(view, b.Key, b.Value))) + ".");
            bonuses.Modulate = s_green;
            _page.AddChild(bonuses);
        }
        AddChest(game);
    }

    /// <summary>
    /// The guild chest: raid rewards the server is holding until I collect them. Shown on the Raids tab and
    /// at the top of the Marketplace.
    /// </summary>
    private void AddChest(Game game)
    {
        MarketService? market = ModEntry.Market;
        if (market == null) return;
        List<MarketClaim> chest = market.Chest;
        if (chest.Count == 0) return;

        _page.AddChild(new HSeparator());
        _page.AddChild(Heading("Guild chest"));
        _page.AddChild(Hint("Raid rewards wait here until you collect them into your bank."));
        foreach (MarketClaim claim in chest)
        {
            Item? item = BankAccess.FindItem(game, claim.Item);
            int qty = (int)Math.Clamp(claim.Qty, 0, int.MaxValue);
            string id = claim.Id;
            Button collect = Action(market.Collecting(id) ? "Collecting..." : "Collect", "TexturedActionButtonGreen8x", () => market.Collect(id));
            collect.CustomMinimumSize = new Vector2(120, 30);
            collect.Disabled = market.Collecting(id) || item == null;
            Tip(collect, item == null ? "Your game does not have this item." : "");
            _page.AddChild(Row(IconRect(item?.Icon, 28),
                Grow(Text(qty.ToString("N0") + " " + (item == null ? claim.Item : BankAccess.Name(item, qty)) + "   (raid: " + claim.Other + ")")), collect));
        }
    }

    // ---- Raid Stones ----

    private void BuildStones(Game game, GuildInfo guild, RaidService raid, RaidView view)
    {
        _page.AddChild(Text("A Raid Stone is made from one kind of gem and one kind of ore; the pair decides its skill. You need one, equipped in "
            + "the loadout you are wearing, to enter a raid. Clearing raid level 4 with it gives the stone a bonus for you (once), and level 5 a bonus "
            + "for the whole guild (once) that counts while the stone sits in the Guild Tablet."));

        BuildMyStones(game, guild, raid, view);
        _page.AddChild(new HSeparator());
        _page.AddChild(Heading("Create a Raid Stone"));

        RaidRecipe? chosen = view.Recipes.FirstOrDefault(r => r.Skill == _recipeSkill) ?? view.Recipes.FirstOrDefault();
        var list = new VBoxContainer { CustomMinimumSize = new Vector2(220, 0) };
        list.AddThemeConstantOverride("separation", 2);
        foreach (RaidRecipe recipe in view.Recipes)
        {
            string skill = recipe.Skill;
            Button pick = Action(recipe.Name, recipe == chosen ? "TexturedActionButtonGreen8x" : "TexturedButton8x", () =>
            {
                _recipeSkill = skill;
                RebuildMarket();
                // The costs and the Create button are at the top; picked from far down the list they would be out of sight.
                if (_page.GetParent() is ScrollContainer scroll) scroll.ScrollVertical = 0;
            });
            pick.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            pick.Alignment = HorizontalAlignment.Left;
            pick.ClipText = true;
            pick.CustomMinimumSize = new Vector2(0, 28);
            pick.AddThemeFontSizeOverride("font_size", 14);
            if (RaidService.WhyNotCraftable(game, recipe) != null) pick.Modulate = new Color(1, 1, 1, 0.7f);
            list.AddChild(Row(StoneBadge(game, view, recipe.Skill, 28), pick));
        }

        var detail = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        detail.AddThemeConstantOverride("separation", 6);
        if (chosen != null) BuildRecipe(game, guild, raid, view, chosen, detail);

        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 12);
        columns.AddChild(list);
        columns.AddChild(new VSeparator());
        columns.AddChild(detail);
        _page.AddChild(columns);
    }

    private void BuildRecipe(Game game, GuildInfo guild, RaidService raid, RaidView view, RaidRecipe recipe, VBoxContainer detail)
    {
        Item? gem = BankAccess.FindItem(game, recipe.Gem);
        Item? ore = BankAccess.FindItem(game, recipe.Ore);
        Label title = Short(recipe.Name + " Raid Stone");
        title.AddThemeFontSizeOverride("font_size", 18);
        title.Modulate = new Color(0.95f, 0.8f, 0.4f);
        detail.AddChild(Row(StoneBadge(game, view, recipe.Skill, 44), title));

        string covers = recipe.Skills.Count > 1 ? string.Join(", ", recipe.Skills) : recipe.Name;
        detail.AddChild(Text("Level 4 bonus: " + view.PlayerBonus + "% " + (recipe.Interval ? "XP or shorter interval" : "XP") + " in " + covers
            + ". Level 3 resources: " + (recipe.Skills.Count > 1 ? "none for this stone." : "from " + recipe.Name + ", only ones you have unlocked.")));

        detail.AddChild(Heading("Costs"));
        foreach (Item? item in new[] { gem, ore })
        {
            if (item == null)
            {
                detail.AddChild(Text("An item your game does not have."));
                continue;
            }
            long owned = BankAccess.Owned(game, item);
            Label cost = Short(owned.ToString("N0") + " / " + recipe.Qty.ToString("N0") + "  " + BankAccess.Name(item, 2));
            cost.Modulate = owned >= recipe.Qty ? s_green : s_red;
            detail.AddChild(Row(IconRect(item.Icon, 28), cost));
        }

        string? blocked = RaidService.WhyNotCraftable(game, recipe);
        Button create = Confirm("Create (uses the gems and ore)", "TexturedActionButtonGreen8x", () => raid.Craft(game, guild.Id, recipe));
        create.CustomMinimumSize = new Vector2(280, 36);
        create.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        create.Disabled = blocked != null || raid.Busy;
        Tip(create, blocked ?? "");
        detail.AddChild(create);
        if (!view.Unlocked) detail.AddChild(Hint("This guild's first stone unlocks raids for everyone in it."));
    }

    private static string StoneWhere(RaidStone stone, GuildInfo guild, bool worn) =>
        stone.InTablet ? (stone.Tablet == guild.Id ? "In this guild's tablet" : "In another guild's tablet") : worn ? "Equipped in this loadout" : "Carried";

    /// <summary>
    /// My stones, shown like items in the bank: one round picture each, the details on hover, the actions for
    /// the one clicked. A green dot marks the stone equipped in this loadout; a stone in a tablet is faded.
    /// </summary>
    private void BuildMyStones(Game game, GuildInfo guild, RaidService raid, RaidView view)
    {
        string loadout = RaidService.LoadoutName(game);
        _page.AddChild(Heading("Your Raid Stones" + (loadout.Length > 0 ? "   (loadout: " + loadout + ")" : "")));
        if (view.Stones.Count == 0)
        {
            _page.AddChild(Text("You have none yet. Create one below."));
            return;
        }

        const int size = 46;
        string equipped = raid.EquippedId(game);
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 6);
        flow.AddThemeConstantOverride("v_separation", 6);
        foreach (RaidStone stone in view.Stones)
        {
            string id = stone.Id;
            bool worn = id == equipped && !stone.InTablet;
            bool picked = id == _myStone;
            var slot = new Button
            {
                CustomMinimumSize = new Vector2(size, size),
                Icon = StoneFace(game, view, stone.Skill),
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Center,
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            };
            Tip(slot, StoneName(view, stone.Skill) + "\n" + StoneWhere(stone, guild, worn)
                    + "\nYour bonus (level 4): " + (stone.L4Kind.Length > 0 ? PlayerBonusText(stone.L4Kind, stone.L4Value) + ", while equipped" : "not earned yet")
                    + "\nGuild bonus (level 5): " + (stone.L5Id.Length > 0 ? BonusText(view, stone.L5Id, stone.L5Value) + ", while in the tablet" : "not earned yet"));
            StyleBoxFlat look = SlotLook(view, stone.Skill, size, picked);
            foreach (string state in new[] { "normal", "hover", "pressed", "focus" }) slot.AddThemeStyleboxOverride(state, look);
            AddSkillCorner(slot, stone.Skill, size);
            if (stone.InTablet) slot.Modulate = new Color(1, 1, 1, 0.5f);
            if (worn)
            {
                var dot = new Panel { Size = new Vector2(14, 14), Position = new Vector2(size - 14, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
                dot.AddThemeStyleboxOverride("panel", Round(s_green, new Color(0, 0, 0, 0.8f), 7, 2));
                slot.AddChild(dot);
            }
            slot.Pressed += () =>
            {
                _myStone = picked ? null : id;
                RebuildMarket();
            };
            flow.AddChild(slot);
        }
        _page.AddChild(flow);

        RaidStone? shown = view.Stones.FirstOrDefault(s => s.Id == _myStone);
        if (shown == null)
        {
            _page.AddChild(Hint("Hover over a stone to see what it has, click it to equip it, move it to the tablet or destroy it. "
                + "Green dot: equipped in this loadout. Faded: in a Guild Tablet."));
            return;
        }

        string shownId = shown.Id;
        bool shownWorn = shownId == equipped && !shown.InTablet;
        Label name = Short(StoneName(view, shown.Skill) + "  -  " + StoneWhere(shown, guild, shownWorn));
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        if (shownWorn) name.Modulate = s_green;
        var row = new List<Control> { StoneBadge(game, view, shown.Skill, 34), Grow(name) };
        if (shown.InTablet)
        {
            string tablet = shown.Tablet;
            row.Add(Small("Take out", "TexturedButton8x", () => raid.SetTablet(tablet, shownId, false)));
        }
        else
        {
            row.Add(shownWorn
                ? Small("Unequip", "TexturedButton8x", () => raid.Equip(game, null))
                : Small("Equip", "TexturedActionButtonGreen8x", () => raid.Equip(game, shownId)));
            Button place = Small("To tablet", "TexturedButton8x", () => raid.SetTablet(guild.Id, shownId, true));
            Tip(place, shown.L5Id.Length > 0
                ? "Put it in this guild's tablet: its guild bonus then counts for everyone, and it gives you nothing while it is there."
                : "This stone has no guild bonus yet, so it would add nothing to the tablet.");
            row.Add(place);
            Button destroy = Confirm("Destroy", "TexturedButtonCancel8x", () =>
            {
                _myStone = null;
                raid.Destroy(guild.Id, shownId);
            });
            destroy.CustomMinimumSize = new Vector2(84, 26);
            destroy.AddThemeFontSizeOverride("font_size", 13);
            destroy.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.Add(destroy);
        }
        _page.AddChild(Row(row.ToArray()));
        _page.AddChild(Hint(StoneBonuses(view, shown)));
    }

    private static Button Small(string text, string variation, Action onPressed)
    {
        Button button = Action(text, variation, onPressed);
        button.CustomMinimumSize = new Vector2(84, 26);
        button.AddThemeFontSizeOverride("font_size", 13);
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return button;
    }

    // ---- Guild Tablet ----

    private static StyleBoxFlat Round(Color fill, Color border, int radius, int width = 2) => new()
    {
        BgColor = fill,
        BorderColor = border,
        BorderWidthLeft = width, BorderWidthTop = width, BorderWidthRight = width, BorderWidthBottom = width,
        CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        CornerDetail = 16,
    };

    private void BuildTablet(Game game, GuildInfo guild, RaidService raid, RaidView view)
    {
        _page.AddChild(Text("The Guild Tablet holds " + view.TabletSlots + " Raid Stones. A stone's guild bonus (from raid level 5) counts for every member, "
            + "but only while the stone is in here, and bonuses of the same kind add up (to " + view.BonusCap + "% at most). A stone in the tablet "
            + "gives its owner nothing: it is either equipped or in the tablet."));
        Label total = Text(view.Bonuses.Count == 0 ? "No guild bonus yet."
            : "The guild has: " + string.Join(", ", view.Bonuses.Select(b => BonusText(view, b.Key, b.Value))) + ".");
        total.Modulate = view.Bonuses.Count == 0 ? s_dim : s_green;
        _page.AddChild(total);

        const int size = 44;
        var rows = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        rows.AddThemeConstantOverride("separation", 5);
        int index = 0;
        int slots = Math.Max(view.TabletSlots, view.Tablet.Count);
        var layout = new List<int>(s_tabletRows);
        // A server with a different tablet size: extra rows of eight, or fewer slots in the last rows.
        for (int extra = slots - layout.Sum(); extra > 0; extra -= 8) layout.Add(Math.Min(8, extra));
        foreach (int count in layout)
        {
            var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            row.AddThemeConstantOverride("separation", 5);
            for (int i = 0; i < count && index < slots; i++, index++)
            {
                RaidStone? stone = index < view.Tablet.Count ? view.Tablet[index] : null;
                if (stone == null)
                {
                    var empty = new Panel { CustomMinimumSize = new Vector2(size, size) };
                    Tip(empty, "Empty slot");
                    empty.AddThemeStyleboxOverride("panel", Round(new Color(0, 0, 0, 0.35f), new Color(0.35f, 0.3f, 0.22f), size / 2, 1));
                    row.AddChild(empty);
                    continue;
                }
                string id = stone.Id;
                bool picked = id == _tabletStone;
                var slot = new Button
                {
                    CustomMinimumSize = new Vector2(size, size),
                    Icon = StoneFace(game, view, stone.Skill),
                    ExpandIcon = true,
                    IconAlignment = HorizontalAlignment.Center,
                    FocusMode = Control.FocusModeEnum.None,
                    MouseDefaultCursorShape = Control.CursorShape.PointingHand,
                };
                Tip(slot, StoneName(view, stone.Skill) + "\nFrom " + stone.OwnerName + "\n"
                        + (stone.L5Id.Length > 0 ? BonusText(view, stone.L5Id, stone.L5Value) : "No guild bonus yet"));
                // Ringed in its gem's colour; the one picked gets a wide white ring, and a stone without a
                // guild bonus (it gives the guild nothing yet) is shown faded.
                StyleBoxFlat look = SlotLook(view, stone.Skill, size, picked);
                AddSkillCorner(slot, stone.Skill, size);
                if (stone.L5Id.Length == 0) slot.Modulate = new Color(1, 1, 1, 0.5f);
                foreach (string state in new[] { "normal", "hover", "pressed", "focus" }) slot.AddThemeStyleboxOverride(state, look);
                slot.Pressed += () =>
                {
                    _tabletStone = picked ? null : id;
                    RebuildMarket();
                };
                row.AddChild(slot);
            }
            rows.AddChild(row);
        }

        // The round tablet itself.
        // The picture has a wide carved rim: its flat face is the inner three quarters, so the tablet is made
        // large enough for the outermost slots (3.5 slots across, 1.5 up from the middle) to stay on the face.
        Texture2D? art = Icons.Art("tablet.png");
        const int gap = 5;
        double reach = Math.Sqrt(3.5 * 3.5 + 1.5 * 1.5) * (size + gap) + size / 2.0;
        int width = art != null ? (int)Math.Ceiling(2 * reach / 0.75) : 8 * (size + gap) + 70;
        var tablet = new PanelContainer { CustomMinimumSize = new Vector2(width, width), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        // With a picture built into the mod (Assets\tablet.png) the tablet is that picture; without, a plain disc.
        StyleBox stoneLook = art != null
            ? new StyleBoxTexture { Texture = art }
            : Round(new Color(0.22f, 0.2f, 0.17f), new Color(0.55f, 0.47f, 0.3f), width / 2, 4);
        stoneLook.ContentMarginLeft = stoneLook.ContentMarginTop = stoneLook.ContentMarginRight = stoneLook.ContentMarginBottom = 30;
        tablet.AddThemeStyleboxOverride("panel", stoneLook);
        tablet.AddChild(rows);
        _page.AddChild(tablet);
        _page.AddChild(Hint(view.Tablet.Count + " of " + view.TabletSlots + " slots filled. Click a stone to see it. The small icon on a stone is its skill; "
            + "faded stones have no guild bonus yet. Put one of yours in from the Raid Stones page. "
            + (guild.Rank == "member" ? "You can take out the stones you placed; the owner and officers manage the rest."
                : "As " + (guild.Rank == "owner" ? "owner" : "an officer") + " you can take out anyone's stone; it goes back to its owner.")));

        RaidStone? shown = view.Tablet.FirstOrDefault(s => s.Id == _tabletStone);
        if (shown == null) return;
        bool mine = shown.OwnerId == _service.SteamId;
        Label about = Text(StoneName(view, shown.Skill) + " from " + (mine ? "you" : shown.OwnerName) + ": "
            + (shown.L5Id.Length > 0 ? BonusText(view, shown.L5Id, shown.L5Value) : "no guild bonus yet") + ".");
        var line = new List<Control> { StoneBadge(game, view, shown.Skill, 34), Grow(about) };
        if (mine || guild.Rank != "member")
        {
            string id = shown.Id;
            Button take = Small("Take out", "TexturedButton8x", () =>
            {
                _tabletStone = null;
                raid.SetTablet(guild.Id, id, false);
            });
            Tip(take, mine ? "Back to you." : "Back to its owner.");
            line.Add(take);
        }
        _page.AddChild(Row(line.ToArray()));
    }

    // ---- waiting area and fight ----

    /// <summary>
    /// What hovering the boss's picture shows: its health and combat level for the party as it stands (the
    /// server works them out, see RaidFight), next to what the monster is like outside a raid.
    /// </summary>
    private static string BossTip(RaidFight fight, RaidView view, Enemy? boss, string bossName, bool waiting)
    {
        var tip = new System.Text.StringBuilder(bossName);
        if (fight.MaxHp <= 0)
        {
            tip.Append("\nIts health and combat level are set for the party when the raid starts.");
            return tip.ToString();
        }
        List<RaidFighter> party = fight.Fighters.Where(f => !f.Left).ToList();
        tip.Append("\nCombat level: ").Append(fight.BossLevel.ToString("N0"));
        if (boss != null) tip.Append("  (normally ").Append(boss.CombatLevel.ToString("N0")).Append(')');
        tip.Append("\nHealth: ");
        if (!waiting) tip.Append(Math.Max(0, fight.Hp).ToString("N0")).Append(" / ");
        tip.Append(fight.MaxHp.ToString("N0"));
        if (boss != null) tip.Append("  (normally ").Append(boss.BaseMaxHitpoints.ToString("N0")).Append(')');
        if (boss != null)
        {
            // The same rule RaidBoss uses to scale the damage of my game's copy.
            double hits = Math.Clamp(fight.BossLevel / (double)Math.Max(1, boss.CombatLevel), 0.25, 4.0);
            tip.Append("\nDamage: ").Append(Math.Round(hits * 100).ToString("N0")).Append("% of a normal ").Append(bossName).Append("'s");
        }
        tip.Append("\n\nSized for ").Append(party.Count == 1 ? "1 player" : party.Count + " players")
            .Append(" dealing ").Append(party.Sum(f => f.Dps).ToString("N0")).Append(" damage per second together.");
        RaidLevel? info = view.Levels.FirstOrDefault(l => l.Level == fight.Level);
        if (info != null)
        {
            tip.Append("\nPlanned to last about ").Append(info.Seconds).Append(" seconds.");
            if (info.Mult > 1) tip.Append("\nLevel ").Append(info.Level).Append(" bosses are ").Append(Math.Round((info.Mult - 1) * 100)).Append("% above the party.");
        }
        if (waiting) tip.Append("\n\nThese numbers change as players join or leave, and are fixed when the raid starts.");
        return tip.ToString();
    }

    private void BuildRaidFight(Game game, RaidService raid, RaidFight fight, RaidView view)
    {
        bool waiting = fight.State == "waiting";
        string me = _service.SteamId;
        fight = RaidService.WithBoss(game, fight); // While waiting: the boss for everyone here now.
        Enemy? boss = RaidBoss.Find(game, fight.BossId, fight.BossArea);
        string bossName = boss?.DisplayName.Message ?? fight.BossName;

        Label title = Short("Level " + fight.Level + " raid: " + bossName);
        title.AddThemeFontSizeOverride("font_size", 19);
        title.Modulate = new Color(0.95f, 0.8f, 0.4f);
        var head = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        head.AddChild(title);
        if (waiting)
        {
            head.AddChild(Text("Waiting area. The fight needs at least " + view.MinParty + " players and holds " + view.MaxParty
                + ". When it starts, your character stops what it is doing and fights the boss. The boss is sized for everyone here."));
            // A server from before the preview sends no size until the raid starts.
            if (fight.MaxHp > 0)
            {
                head.AddChild(Short("Boss right now: " + fight.MaxHp.ToString("N0") + " health, combat level " + fight.BossLevel
                    + "."));
            }
        }
        else
        {
            var health = new ProgressBar
            {
                MinValue = 0, MaxValue = Math.Max(1, fight.MaxHp), Value = Math.Clamp(fight.Hp, 0, Math.Max(1, fight.MaxHp)), ShowPercentage = false,
                CustomMinimumSize = new Vector2(0, 22), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            health.Modulate = new Color(1f, 0.5f, 0.45f);
            head.AddChild(health);
            head.AddChild(Short("Boss health " + Math.Max(0, fight.Hp).ToString("N0") + " / " + fight.MaxHp.ToString("N0") + "   Combat level " + fight.BossLevel));
        }
        TextureRect picture = IconRect(boss?.Sprite, 96);
        picture.MouseFilter = Control.MouseFilterEnum.Stop;
        picture.MouseDefaultCursorShape = Control.CursorShape.Help;
        string bossTip = BossTip(fight, view, boss, bossName, waiting);
        Tip(picture, bossTip);
        _page.AddChild(Row(picture, head));
        // In the waiting area the page has the room, and it is redrawn every few seconds, which would close
        // a hover box: the boss's details are written out here instead of only shown on hover.
        if (waiting && fight.MaxHp > 0)
        {
            int firstLine = bossTip.IndexOf('\n');
            if (firstLine >= 0) _page.AddChild(Hint(bossTip.Substring(firstLine + 1).Replace("\n\n", "\n")));
        }

        var boxes = new GridContainer { Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        boxes.AddThemeConstantOverride("h_separation", 8);
        boxes.AddThemeConstantOverride("v_separation", 8);
        foreach (RaidFighter fighter in fight.Fighters) boxes.AddChild(FighterBox(fighter, fighter.Id == me, fighter.Id == fight.LeaderId, waiting, view, fight));
        _page.AddChild(boxes);

        RaidFighter? mine = fight.Fighters.FirstOrDefault(f => f.Id == me);
        if (!waiting && mine is { Alive: false })
        {
            Label fallen = Text("You have fallen. Stay and watch: if the others win, you are rewarded too. Leaving gives nothing.");
            fallen.Modulate = s_red;
            _page.AddChild(fallen);
        }
        if (mine is { Helper: true })
        {
            _page.AddChild(Hint("You already had this level's reward this week, so you are helping: no reward and no guild raid XP for you."));
        }

        if (waiting)
        {
            bool leader = fight.LeaderId == me;
            int here = fight.Fighters.Count;
            Button invite = Action("Send Raid Request", "TexturedButton8x", raid.Invite);
            invite.CustomMinimumSize = new Vector2(190, 36);
            Tip(invite, "Asks every guild mate who is online to join. They see it within about a minute.");
            Button start = Action("Start the raid", "TexturedActionButtonGreen8x", () => { Game? now = ModEntry.CurrentGame(); if (now != null) raid.Start(now); });
            start.CustomMinimumSize = new Vector2(170, 36);
            start.Disabled = !leader || here < view.MinParty;
            Tip(start, !leader ? "Only the player who opened the raid can start it." : here < view.MinParty ? "A raid needs at least " + view.MinParty + " players." : "");
            Button leave = Action("Leave", "TexturedButtonCancel8x", () => raid.Leave());
            leave.CustomMinimumSize = new Vector2(110, 36);
            _page.AddChild(Row(invite, start, leave));
        }
        else
        {
            Button leave = Confirm("Leave the raid (no reward)", "TexturedButtonCancel8x", () => raid.Leave());
            leave.CustomMinimumSize = new Vector2(250, 36);
            leave.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            _page.AddChild(leave);
            _page.AddChild(Hint("You can close this window and watch the fight on the Combat page. Stopping combat, or fighting something else, counts as leaving."));
        }
    }

    /// <summary>One fighter: name, health, damage dealt, and a skull and crossbones once they have fallen or left.</summary>
    /// <summary>What hovering a player's card shows: what they came into the raid with, as the server counts it.</summary>
    private static string FighterTip(RaidFighter fighter, bool me, bool leader, bool waiting, RaidView view, RaidFight fight)
    {
        var tip = new System.Text.StringBuilder(fighter.Name);
        if (me) tip.Append(" (you)");
        if (leader) tip.Append("  -  leader");
        tip.Append("\nCombat level: ").Append(fighter.Level.ToString("N0"));
        tip.Append("\nDamage per second: ").Append(fighter.Dps.ToString("N0"));
        tip.Append("\nHealth: ");
        if (!waiting) tip.Append(Math.Clamp(fighter.Hp, 0, Math.Max(1, fighter.MaxHp)).ToString("N0")).Append(" / ");
        tip.Append(fighter.MaxHp.ToString("N0"));
        tip.Append("\nRaid Stone: ").Append(StoneName(view, fighter.Skill));
        if (!waiting) tip.Append("\nDamage dealt: ").Append(fighter.Damage.ToString("N0"));
        RaidLevel? info = view.Levels.FirstOrDefault(l => l.Level == fight.Level);
        if (info != null && !fighter.Left)
        {
            tip.Append("\n\n").Append(waiting ? "Adds " : "Added ").Append(Math.Round(fighter.Dps * info.Seconds * info.Mult).ToString("N0"))
                .Append(" to the boss's health.");
        }
        tip.Append(fighter.Helper
            ? "\nHelping: already had this week's reward for this level, so gets none."
            : "\nGets this level's reward if the raid is won.");
        if (fighter.Left) tip.Append("\nLeft the raid.");
        else if (!waiting && !fighter.Alive) tip.Append("\nFallen: stays to watch and is still rewarded.");
        return tip.ToString();
    }

    private Control FighterBox(RaidFighter fighter, bool me, bool leader, bool waiting, RaidView view, RaidFight fight)
    {
        bool down = !waiting && (!fighter.Alive || fighter.Left);
        var box = new PanelContainer { CustomMinimumSize = new Vector2(196, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        StyleBoxFlat look = Round(new Color(0.1f, 0.09f, 0.07f, 0.9f), down ? s_red.Darkened(0.3f) : me ? s_green.Darkened(0.2f) : new Color(0.4f, 0.35f, 0.27f), 6, 2);
        look.ContentMarginLeft = look.ContentMarginRight = 8;
        look.ContentMarginTop = look.ContentMarginBottom = 6;
        box.AddThemeStyleboxOverride("panel", look);

        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 3);
        Label name = Short(fighter.Name + (me ? " (you)" : ""));
        name.ClipText = true;
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        // The colour they picked under "My look", as everywhere else their name shows.
        if (down) name.Modulate = s_dim;
        else Looks.Tint(name, Looks.ColorOf(_service, _service.MemberById(fighter.Id)));
        Tip(box, FighterTip(fighter, me, leader, waiting, view, fight));
        box.MouseDefaultCursorShape = Control.CursorShape.Help;
        var top = new List<Control>();
        if (down)
        {
            TextureRect skull = IconRect(Icons.Skull, 26);
            Tip(skull, fighter.Left ? "Left the raid" : "Fallen");
            skull.MouseFilter = Control.MouseFilterEnum.Stop;
            top.Add(skull);
        }
        top.Add(name);
        rows.AddChild(Row(top.ToArray()));

        if (waiting)
        {
            Label info = Short("Combat level " + fighter.Level + (leader ? "  -  leader" : ""));
            info.Modulate = s_dim;
            info.AddThemeFontSizeOverride("font_size", 13);
            rows.AddChild(info);
            Label stone = Short(StoneName(view, fighter.Skill) + (fighter.Helper ? "  -  helping" : ""));
            stone.AddThemeFontSizeOverride("font_size", 13);
            stone.Modulate = s_dim;
            rows.AddChild(stone);
        }
        else
        {
            long hp = down ? 0 : Math.Clamp(fighter.Hp, 0, Math.Max(1, fighter.MaxHp));
            var health = new ProgressBar
            {
                MinValue = 0, MaxValue = Math.Max(1, fighter.MaxHp), Value = hp, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 12),
            };
            health.Modulate = down ? new Color(0.5f, 0.5f, 0.5f) : new Color(0.5f, 0.95f, 0.5f);
            health.MouseFilter = Control.MouseFilterEnum.Ignore; // So hovering it still shows the card's tooltip.
            rows.AddChild(health);
            Label info = Short(fighter.Left ? "Left the raid" : !fighter.Alive ? "Fallen" : hp.ToString("N0") + " / " + fighter.MaxHp.ToString("N0") + " HP");
            info.AddThemeFontSizeOverride("font_size", 13);
            if (down) info.Modulate = s_red;
            rows.AddChild(info);
            Label damage = Short("Damage " + fighter.Damage.ToString("N0"));
            damage.AddThemeFontSizeOverride("font_size", 13);
            damage.Modulate = s_dim;
            rows.AddChild(damage);
        }
        box.AddChild(rows);
        return box;
    }

    private void BuildRaidResult(Game game, RaidService raid, RaidFight fight, RaidView view)
    {
        bool won = fight.State == "won";
        Label title = Short(won ? "Raid won!" : fight.State == "lost" ? "Raid lost" : "Raid not counted");
        title.AddThemeFontSizeOverride("font_size", 22);
        title.Modulate = won ? s_green : s_red;
        Enemy? boss = RaidBoss.Find(game, fight.BossId, fight.BossArea);
        _page.AddChild(Row(IconRect(boss?.Sprite, 72), title));
        _page.AddChild(Text("Level " + fight.Level + ": " + (boss?.DisplayName.Message ?? fight.BossName)));

        if (!won)
        {
            _page.AddChild(Text(fight.State == "lost"
                ? (fight.Reason == "timeout" ? "The boss outlasted the party." : "Every fighter fell or left.") + " Nothing is lost: you can try again."
                : "The boss fell faster than the guild server accepts for this party, so the raid was not counted. Nobody was rewarded."));
        }
        else if (fight.Reward == null)
        {
            RaidFighter? mine = fight.Fighters.FirstOrDefault(f => f.Id == _service.SteamId);
            _page.AddChild(Text(mine is { Left: true } ? "You left before the end, so there is no reward for you."
                : "You already had this level's reward this week, so you helped: no reward this time."));
        }
        else
        {
            RaidReward reward = fight.Reward;
            _page.AddChild(Heading("Your reward"));
            _page.AddChild(Row(IconRect(BankAccess.Gold(game)?.Icon, 26), Grow(Text(reward.Gold.ToString("N0") + " gold, on its way to your bank."))));
            if (reward.Item.Length > 0)
            {
                Item? item = BankAccess.FindItem(game, reward.Item);
                int qty = (int)Math.Clamp(reward.Qty, 0, int.MaxValue);
                _page.AddChild(Row(IconRect(item?.Icon, 26), Grow(Text(qty.ToString("N0") + " " + (item == null ? reward.Item : BankAccess.Name(item, qty))
                    + ", waiting in the guild chest (Raids tab and Marketplace)."))));
            }
            if (reward.L4Kind.Length > 0)
            {
                _page.AddChild(Text("Your Raid Stone gained " + PlayerBonusText(reward.L4Kind, reward.L4Value) + " in its skill, while it is equipped."));
            }
            if (reward.L5Id.Length > 0)
            {
                _page.AddChild(Text("Your Raid Stone gained " + BonusText(view, reward.L5Id, reward.L5Value) + " for the guild. Put it in the Guild Tablet to switch it on."));
            }
            if (fight.Level >= 4 && reward.L4Kind.Length == 0 && reward.L5Id.Length == 0)
            {
                _page.AddChild(Hint("This stone already had this level's bonus: a stone earns each bonus once."));
            }
        }

        _page.AddChild(Heading("Fighters"));
        foreach (RaidFighter fighter in fight.Fighters.OrderByDescending(f => f.Damage))
        {
            Label line = Text(fighter.Name + ": " + fighter.Damage.ToString("N0") + " damage"
                + (fighter.Left ? "  (left)" : !fighter.Alive ? "  (fallen)" : "") + (fighter.Helper ? "  (helping)" : ""));
            if (fighter.Left || !fighter.Alive) line.Modulate = s_dim;
            _page.AddChild(line);
        }
        Button close = Action("Back to raids", "TexturedActionButtonGreen8x", raid.Dismiss);
        close.CustomMinimumSize = new Vector2(190, 36);
        close.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _page.AddChild(close);
    }
}
