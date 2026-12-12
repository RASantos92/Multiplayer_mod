using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Combat;
using Godot;
using Melvor2.Chat.GameState;
using Melvor2.Chat.Guilds;

namespace Melvor2.Chat;

/// <summary>
/// The Raids tab of the Guild window:
///   - Raids: the guild's raid level, the week, the five levels with their rewards, the waiting areas that are
///     open, and the guild chest;
///   - Raid Stones: the crafting screen (pick a stone on the left, see what it costs and gives on the right),
///     and my stones with the Raid Stone slot of the loadout I am wearing;
///   - Guild Tablet: the round tablet with its 50 slots and the bonuses it gives the guild;
///   - while I am in a raid: the waiting area, then the fight with one box per fighter.
/// </summary>
internal sealed partial class GuildWindow
{
    private enum RaidPage { Raids, Stones, Tablet }

    /// <summary>Slots per row of the round Guild Tablet: 50 in all.</summary>
    private static readonly int[] s_tabletRows = { 4, 6, 8, 7, 7, 8, 6, 4 };

    private static readonly Color s_red = new(1f, 0.45f, 0.4f);

    private bool _raids;
    private Button _raidsButton = null!;
    private RaidPage _raidPage;
    private string? _recipeSkill;
    private string? _tabletStone;
    private double _sinceRaids;

    private void OpenRaidsTab()
    {
        _manage = false;
        _market = false;
        _grounds = false;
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
        foreach ((RaidPage page, string name) in new[] { (RaidPage.Raids, "Raids"), (RaidPage.Stones, "Raid Stones"), (RaidPage.Tablet, "Guild Tablet") })
        {
            RaidPage target = page;
            Button button = Action(name, _raidPage == page ? "TexturedActionButtonGreen8x" : "TexturedButton8x", () =>
            {
                _raidPage = target;
                RebuildMarket();
            });
            button.CustomMinimumSize = new Vector2(150, 32);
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

    private static string TimeLeft(long ms)
    {
        if (ms <= 0) return "now";
        long hours = ms / (60 * 60 * 1000);
        if (hours >= 48) return hours / 24 + " days";
        if (hours >= 2) return hours + " hours";
        return Math.Max(1, ms / 60000) + " minutes";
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

        var bar = new ProgressBar
        {
            MinValue = 0, MaxValue = Math.Max(1, view.XpNeed), Value = Math.Min(view.Xp, view.XpNeed), ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 12), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        Label level = Short("Guild raid level " + view.Level);
        level.AddThemeFontSizeOverride("font_size", 17);
        level.Modulate = new Color(0.95f, 0.8f, 0.4f);
        Label xp = Short(view.XpNeed > 0 ? view.Xp.ToString("N0") + " / " + view.XpNeed.ToString("N0") + " XP" : "Highest level");
        xp.Modulate = s_dim;
        _page.AddChild(Row(level, bar, xp));
        _page.AddChild(Hint("Raid gold +" + view.GoldBonus + "% from the guild's raid level (1% more every 5 levels)."
            + (view.WeekEnd > 0 ? " This week ends in " + TimeLeft(view.WeekEnd - _service.ServerNow) + "." : " The guild's week starts with its first raid.")
            + (view.Weekly.Length > 0 ? " This week's level 5 stone bonus: " + BonusText(view, view.Weekly, view.BonusList.FirstOrDefault(b => b.Id == view.Weekly)?.Value ?? 0) + "." : "")));

        RaidStone? stone = raid.Equipped(game);
        string loadout = RaidService.LoadoutName(game);
        Label slot = Text(stone == null
            ? "No Raid Stone in this loadout" + (loadout.Length > 0 ? " (" + loadout + ")" : "") + ". You need one to raid: equip or create one under Raid Stones."
            : "Raid Stone in this loadout" + (loadout.Length > 0 ? " (" + loadout + ")" : "") + ": " + StoneName(view, stone.Skill) + ". " + StoneBonuses(view, stone));
        slot.Modulate = stone == null ? s_red : s_green;
        _page.AddChild(Row(IconRect(stone == null ? null : StoneIcon(game, view, stone.Skill), 28), Grow(slot)));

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
            open.TooltipText = stone == null ? "Equip a Raid Stone first." : "Open a waiting area for this level. Your game picks the boss.";
            table.AddChild(open);
        }
        _page.AddChild(table);

        _page.AddChild(new HSeparator());
        _page.AddChild(Heading("Raids in this guild right now"));
        if (view.Fights.Count == 0) _page.AddChild(Text("Nobody is raiding. Open a level above, then send a Raid Request."));
        foreach (RaidFight fight in view.Fights)
        {
            string leader = fight.Fighters.FirstOrDefault(f => f.Id == fight.LeaderId)?.Name ?? "";
            Label line = Text("Level " + fight.Level + ": " + fight.BossName + "   (" + fight.Fighters.Count(f => !f.Left) + " of " + view.MaxParty
                + (leader.Length > 0 ? ", opened by " + leader : "") + ")");
            if (fight.State == "waiting")
            {
                string id = fight.Id;
                Button join = Action(fight.Invited ? "Join (you are asked)" : "Join", "TexturedActionButtonGreen8x", () => raid.Join(game, guild.Id, id));
                join.CustomMinimumSize = new Vector2(150, 30);
                join.Disabled = stone == null || raid.Busy || fight.Fighters.Count >= view.MaxParty;
                join.TooltipText = stone == null ? "Equip a Raid Stone first." : "";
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
            collect.TooltipText = item == null ? "Your game does not have this item." : "";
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
            });
            pick.Icon = Icons.Skill(recipe.Skill) ?? StoneIcon(game, view, recipe.Skill);
            pick.ExpandIcon = true;
            pick.AddThemeConstantOverride("icon_max_width", 22);
            pick.Alignment = HorizontalAlignment.Left;
            pick.ClipText = true;
            pick.CustomMinimumSize = new Vector2(0, 28);
            pick.AddThemeFontSizeOverride("font_size", 14);
            if (RaidService.WhyNotCraftable(game, recipe) != null) pick.Modulate = new Color(1, 1, 1, 0.7f);
            list.AddChild(pick);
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
        detail.AddChild(Row(IconRect(gem?.Icon, 36), title));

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
        create.TooltipText = blocked ?? "";
        detail.AddChild(create);
        if (!view.Unlocked) detail.AddChild(Hint("This guild's first stone unlocks raids for everyone in it."));

        detail.AddChild(new HSeparator());
        string loadout = RaidService.LoadoutName(game);
        detail.AddChild(Heading("Your Raid Stones" + (loadout.Length > 0 ? "   (loadout: " + loadout + ")" : "")));
        if (view.Stones.Count == 0) detail.AddChild(Text("You have none yet."));
        string equipped = raid.EquippedId(game);
        foreach (RaidStone stone in view.Stones)
        {
            string id = stone.Id;
            bool worn = id == equipped && !stone.InTablet;
            string where = stone.InTablet ? (stone.Tablet == guild.Id ? "In this guild's tablet" : "In another guild's tablet")
                : worn ? "Equipped in this loadout" : "Carried";
            Label text = Text(StoneName(view, stone.Skill) + "  -  " + where + "\n" + StoneBonuses(view, stone));
            text.AddThemeFontSizeOverride("font_size", 14);
            if (worn) text.Modulate = s_green;

            var buttons = new List<Control>();
            if (stone.InTablet)
            {
                string tablet = stone.Tablet;
                buttons.Add(Small("Take out", "TexturedButton8x", () => raid.SetTablet(tablet, id, false)));
            }
            else
            {
                buttons.Add(worn
                    ? Small("Unequip", "TexturedButton8x", () => raid.Equip(game, null))
                    : Small("Equip", "TexturedActionButtonGreen8x", () => raid.Equip(game, id)));
                Button place = Small("To tablet", "TexturedButton8x", () => raid.SetTablet(guild.Id, id, true));
                place.TooltipText = stone.L5Id.Length > 0
                    ? "Put it in this guild's tablet: its guild bonus then counts for everyone, and it gives you nothing while it is there."
                    : "This stone has no guild bonus yet, so it would add nothing to the tablet.";
                buttons.Add(place);
                Button destroy = Confirm("Destroy", "TexturedButtonCancel8x", () => raid.Destroy(guild.Id, id));
                destroy.CustomMinimumSize = new Vector2(84, 26);
                destroy.AddThemeFontSizeOverride("font_size", 13);
                destroy.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                buttons.Add(destroy);
            }
            var row = new List<Control> { IconRect(StoneIcon(game, view, stone.Skill), 26), Grow(text) };
            row.AddRange(buttons);
            detail.AddChild(Row(row.ToArray()));
        }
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
                    var empty = new Panel { CustomMinimumSize = new Vector2(size, size), TooltipText = "Empty slot" };
                    empty.AddThemeStyleboxOverride("panel", Round(new Color(0, 0, 0, 0.35f), new Color(0.35f, 0.3f, 0.22f), size / 2, 1));
                    row.AddChild(empty);
                    continue;
                }
                string id = stone.Id;
                bool picked = id == _tabletStone;
                var slot = new Button
                {
                    CustomMinimumSize = new Vector2(size, size),
                    Icon = StoneIcon(game, view, stone.Skill),
                    ExpandIcon = true,
                    IconAlignment = HorizontalAlignment.Center,
                    FocusMode = Control.FocusModeEnum.None,
                    MouseDefaultCursorShape = Control.CursorShape.PointingHand,
                    TooltipText = StoneName(view, stone.Skill) + "\nFrom " + stone.OwnerName + "\n"
                        + (stone.L5Id.Length > 0 ? BonusText(view, stone.L5Id, stone.L5Value) : "No guild bonus yet"),
                };
                StyleBoxFlat look = Round(new Color(0.16f, 0.13f, 0.09f), picked ? new Color(0.95f, 0.8f, 0.4f) : stone.L5Id.Length > 0 ? s_green : new Color(0.5f, 0.45f, 0.35f), size / 2);
                look.ContentMarginLeft = look.ContentMarginTop = look.ContentMarginRight = look.ContentMarginBottom = 7;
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
        int width = 8 * (size + 5) + 70;
        var tablet = new PanelContainer { CustomMinimumSize = new Vector2(width, width), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        StyleBoxFlat stoneLook = Round(new Color(0.22f, 0.2f, 0.17f), new Color(0.55f, 0.47f, 0.3f), width / 2, 4);
        stoneLook.ContentMarginLeft = stoneLook.ContentMarginTop = stoneLook.ContentMarginRight = stoneLook.ContentMarginBottom = 30;
        tablet.AddThemeStyleboxOverride("panel", stoneLook);
        tablet.AddChild(rows);
        _page.AddChild(tablet);
        _page.AddChild(Hint(view.Tablet.Count + " of " + view.TabletSlots + " slots filled. Click a stone to see it. Put one of yours in from the Raid Stones page."));

        RaidStone? shown = view.Tablet.FirstOrDefault(s => s.Id == _tabletStone);
        if (shown == null) return;
        bool mine = shown.OwnerId == _service.SteamId;
        Label about = Text(StoneName(view, shown.Skill) + " from " + (mine ? "you" : shown.OwnerName) + ": "
            + (shown.L5Id.Length > 0 ? BonusText(view, shown.L5Id, shown.L5Value) : "no guild bonus yet") + ".");
        var line = new List<Control> { IconRect(StoneIcon(game, view, shown.Skill), 28), Grow(about) };
        if (mine || guild.Rank != "member")
        {
            string id = shown.Id;
            Button take = Small("Take out", "TexturedButton8x", () =>
            {
                _tabletStone = null;
                raid.SetTablet(guild.Id, id, false);
            });
            take.TooltipText = mine ? "Back to you." : "Back to its owner.";
            line.Add(take);
        }
        _page.AddChild(Row(line.ToArray()));
    }

    // ---- waiting area and fight ----

    private void BuildRaidFight(Game game, RaidService raid, RaidFight fight, RaidView view)
    {
        bool waiting = fight.State == "waiting";
        string me = _service.SteamId;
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
        _page.AddChild(Row(IconRect(boss?.Sprite, 96), head));

        var boxes = new GridContainer { Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        boxes.AddThemeConstantOverride("h_separation", 8);
        boxes.AddThemeConstantOverride("v_separation", 8);
        foreach (RaidFighter fighter in fight.Fighters) boxes.AddChild(FighterBox(fighter, fighter.Id == me, fighter.Id == fight.LeaderId, waiting, view));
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
            invite.TooltipText = "Asks every guild mate who is online to join. They see it within about a minute.";
            Button start = Action("Start the raid", "TexturedActionButtonGreen8x", raid.Start);
            start.CustomMinimumSize = new Vector2(170, 36);
            start.Disabled = !leader || here < view.MinParty;
            start.TooltipText = !leader ? "Only the player who opened the raid can start it." : here < view.MinParty ? "A raid needs at least " + view.MinParty + " players." : "";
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
    private static Control FighterBox(RaidFighter fighter, bool me, bool leader, bool waiting, RaidView view)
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
        if (down) name.Modulate = s_dim;
        var top = new List<Control>();
        if (down)
        {
            TextureRect skull = IconRect(Icons.Skull, 26);
            skull.TooltipText = fighter.Left ? "Left the raid" : "Fallen";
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
