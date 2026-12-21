using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using Godot;
using Melvor2.Chat.GameState;
using Melvor2.Chat.Guilds;

namespace Melvor2.Chat;

/// <summary>
/// The Storage tab of the Guild window: a card for each building of the guild's Shared Storage (Granary,
/// Armory, Treasury), locked until the guild reaches its level. Clicking an open card highlights it and
/// shows what is in it, with panels to put things in from the bank and take them out.
/// </summary>
internal sealed partial class GuildWindow
{
    private static readonly Color s_gold = new(0.95f, 0.8f, 0.35f);

    private bool _storage;
    private Button _storageButton = null!;
    private double _sinceStorage;

    /// <summary>The building whose card is picked.</summary>
    private string? _storeId;
    /// <summary>The list of bank items that could go into the picked building is showing.</summary>
    private bool _storePicking;
    /// <summary>What the amount panel is for: putting in or taking out, an item id or <see cref="StoreGold"/>.</summary>
    private (bool Take, string What)? _storeAct;
    private long _storeAmount = 1;
    private const string StoreGold = "#gold";

    private void OpenStorageTab()
    {
        _manage = false;
        _market = false;
        _grounds = false;
        _raids = false;
        _storage = true;
        _sinceStorage = 0;
        if (_guildId != null) ModEntry.Storage?.Load(_guildId, force: true);
        RebuildPage();
    }

    /// <summary>While the tab is showing, pick up what other members put in and take out.</summary>
    private void TickStorage(double delta)
    {
        if (!_storage || _guildId == null) return;
        _sinceStorage += delta;
        if (_sinceStorage < 2) return;
        _sinceStorage = 0;
        ModEntry.Storage?.Load(_guildId);
    }

    private void BuildStorage(GuildInfo guild)
    {
        StorageService? storage = ModEntry.Storage;
        Game? game = ModEntry.CurrentGame();
        if (storage == null || game == null)
        {
            _page.AddChild(Text("Shared Storage is available while your save is loaded and the game is running."));
            return;
        }
        storage.Load(guild.Id);
        _numbers.Clear();

        if (storage.Missing.Contains(guild.Id))
        {
            _page.AddChild(Text("The guild server does not have Shared Storage yet."));
            return;
        }
        if (!storage.Views.TryGetValue(guild.Id, out StorageView? view))
        {
            _page.AddChild(Text("Loading..."));
            return;
        }
        if (view.Off || view.Stores.Count == 0)
        {
            _page.AddChild(Text("Shared Storage is switched off for you in this guild."));
            return;
        }

        _page.AddChild(Heading("Shared Storage"));
        _page.AddChild(Hint("Buildings the whole guild fills and uses. Each opens at a guild level; the guild is level " + view.Level
            + ". The guild's level grows with raids and while members train or fight together."));

        StoreView? picked = view.Stores.FirstOrDefault(s => s.Id == _storeId && s.Unlocked);
        var cards = new HBoxContainer();
        cards.AddThemeConstantOverride("separation", 10);
        foreach (StoreView store in view.Stores) cards.AddChild(StoreCard(store, view.Level, ReferenceEquals(store, picked)));
        _page.AddChild(cards);

        if (picked == null)
        {
            _storeId = null;
            _storeAct = null;
            _storePicking = false;
            _page.AddChild(Text(view.Stores.Any(s => s.Unlocked)
                ? "Click a building to see what is in it."
                : "Nothing is open yet. The first building opens at guild level " + view.Stores.Min(s => s.Level) + "."));
        }
        else
        {
            int from = _page.GetChildCount();
            BuildStore(game, guild, storage, view, picked);
            BehindStore(picked, from);
        }

        BuildStorageLog(game, view);
    }

    /// <summary>
    /// Puts everything BuildStore added to the page (from child `from` on) into one box with the building's
    /// picture showing faintly behind it.
    /// </summary>
    private void BehindStore(StoreView store, int from)
    {
        Texture2D? art = StoreArt(store);
        if (art == null) return;
        var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 6);
        foreach (Node child in _page.GetChildren().Skip(from).ToList())
        {
            _page.RemoveChild(child);
            rows.AddChild(child);
        }
        // Children of a MarginContainer are stacked; the picture has no size of its own, so the contents set
        // the height (with a floor, so the building still shows behind a near-empty list).
        var stack = new MarginContainer { CustomMinimumSize = new Vector2(0, 300), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        stack.AddChild(new TextureRect
        {
            Texture = art,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(1, 1, 1, 0.16f),
        });
        stack.AddChild(rows);
        _page.AddChild(stack);
    }

    private static Texture2D? StoreArt(StoreView store) =>
        store.Id.All(char.IsAsciiLetterOrDigit) ? Icons.Art("storage_" + store.Id + ".png") : null;

    /// <summary>One building's card: its picture, name and what it holds, or the level that opens it.</summary>
    private Control StoreCard(StoreView store, int guildLevel, bool picked)
    {
        var card = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = store.Unlocked ? Control.CursorShape.PointingHand : Control.CursorShape.Arrow,
        };
        StyleBoxFlat frame = Round(picked ? new Color(0.2f, 0.17f, 0.1f, 0.95f) : new Color(0.1f, 0.09f, 0.07f, 0.9f),
            picked ? s_gold : new Color(0.4f, 0.35f, 0.27f), 8, picked ? 3 : 2);
        frame.ContentMarginLeft = frame.ContentMarginRight = frame.ContentMarginTop = frame.ContentMarginBottom = 8;
        card.AddThemeStyleboxOverride("panel", frame);

        var rows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        rows.AddThemeConstantOverride("separation", 4);
        card.AddChild(rows);

        // The building's picture, cropped to fill the top of the card. Without one the card is text only.
        Texture2D? art = StoreArt(store);
        if (art != null)
        {
            var clip = new Control { CustomMinimumSize = new Vector2(0, 170), ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
            var picture = new TextureRect
            {
                Texture = art,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Modulate = store.Unlocked ? Colors.White : new Color(0.3f, 0.3f, 0.3f),
            };
            picture.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            clip.AddChild(picture);
            rows.AddChild(clip);
        }

        Label name = Short(store.Name);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.AddThemeFontSizeOverride("font_size", 18);
        name.Modulate = store.Unlocked ? s_gold : new Color(0.6f, 0.6f, 0.6f);
        rows.AddChild(name);

        Label about = Hint(store.Text);
        about.HorizontalAlignment = HorizontalAlignment.Center;
        rows.AddChild(about);

        Label state = Hint(store.Unlocked
            ? store.Items.Count + (store.Items.Count == 1 ? " kind of item" : " kinds of item") + (store.HoldsGold ? ", " + store.Gold.ToString("N0") + " gold" : "")
            : "Locked: opens at guild level " + store.Level);
        state.HorizontalAlignment = HorizontalAlignment.Center;
        state.Modulate = store.Unlocked ? s_green : new Color(0.9f, 0.55f, 0.45f);
        rows.AddChild(state);

        string id = store.Id;
        bool open = store.Unlocked;
        int needs = store.Level;
        card.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            if (!open)
            {
                OnNotice("The " + store.Name + " opens at guild level " + needs + ". Your guild is level " + guildLevel + ".");
                return;
            }
            if (_storeId != id)
            {
                _storeId = id;
                _storeAct = null;
                _storePicking = false;
            }
            RebuildMarket();
        };
        return card;
    }

    private void BuildStore(Game game, GuildInfo guild, StorageService storage, StorageView view, StoreView store)
    {
        _page.AddChild(new HSeparator());
        Button put = Action(_storePicking ? "Back to the " + store.Name : "Put items in", _storePicking ? "TexturedButton8x" : "TexturedActionButtonGreen8x", () =>
        {
            _storePicking = !_storePicking;
            _storeAct = null;
            RebuildMarket();
        });
        put.CustomMinimumSize = new Vector2(190, 36);
        _page.AddChild(Row(Grow(Heading(store.Name)), put));

        if (_storeAct is { } act && BuildStoreAmount(game, guild, storage, store, act.Take, act.What)) return;
        _storeAct = null;

        if (_storePicking)
        {
            BuildStorePicker(game, store, view);
            return;
        }

        if (store.HoldsGold)
        {
            Texture2D? coin = BankAccess.Gold(game)?.Icon;
            Button give = Action("Put gold in", "TexturedButton8x", () => StartStoreAct(false, StoreGold));
            Button take = Action("Take gold out", "TexturedButton8x", () => StartStoreAct(true, StoreGold));
            give.CustomMinimumSize = take.CustomMinimumSize = new Vector2(140, 32);
            give.Disabled = BankAccess.GoldBalance(game) < 1;
            take.Disabled = store.Gold < 1 || storage.Busy;
            _page.AddChild(Row(IconRect(coin, 22), Grow(Text("Gold in the " + store.Name + ": " + store.Gold.ToString("N0"))), give, take));
        }

        // Only what this game knows: an item from a newer version of the game cannot be taken out here.
        var shown = new List<(StoredItem Stored, Item Item)>();
        foreach (StoredItem stored in store.Items)
        {
            if (BankAccess.FindItem(game, stored.Item) is Item item) shown.Add((stored, item));
        }
        if (shown.Count == 0)
        {
            _page.AddChild(Text("No items in the " + store.Name + " yet. Click Put items in to add some from your bank."));
            return;
        }

        // Slots like the bank's: the item's picture with how many there are on it. Hovering shows the item,
        // clicking takes some out.
        HFlowContainer slots = SlotGrid();
        foreach ((StoredItem stored, Item item) in shown.OrderBy(s => BankAccess.Name(s.Item), StringComparer.OrdinalIgnoreCase))
        {
            string id = stored.Item;
            slots.AddChild(ItemSlot(item, stored.Qty, storage.Busy, () => StartStoreAct(true, id)));
        }
        _page.AddChild(slots);
        _page.AddChild(Hint("Click an item to take some out.  " + store.Items.Count + " of " + view.MaxKinds + " different items."));
    }

    private static HFlowContainer SlotGrid()
    {
        var slots = new HFlowContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        slots.AddThemeConstantOverride("h_separation", 6);
        slots.AddThemeConstantOverride("v_separation", 6);
        return slots;
    }

    /// <summary>A count short enough for a slot: 4,410 stays, 12,345 becomes 12.3K, then M and B.</summary>
    private static string SlotCount(long n)
    {
        if (n < 10_000) return n.ToString("N0");
        (double value, string unit) = n < 1_000_000 ? (n / 1e3, "K") : n < 1_000_000_000 ? (n / 1e6, "M") : (n / 1e9, "B");
        // Rounded down, so a slot never shows more than is there.
        double shown = Math.Floor(value * 10) / 10;
        return (shown >= 100 ? Math.Floor(shown).ToString("0") : shown.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)) + unit;
    }

    /// <summary>One slot: the item's picture, the count along the bottom, the game's item details on hover.</summary>
    private Control ItemSlot(Item item, long qty, bool disabled, Action pressed)
    {
        var slot = new Button
        {
            CustomMinimumSize = new Vector2(60, 60),
            FocusMode = Control.FocusModeEnum.None,
            Disabled = disabled,
            MouseDefaultCursorShape = disabled ? Control.CursorShape.Arrow : Control.CursorShape.PointingHand,
        };
        StyleBoxFlat rest = Round(new Color(0.07f, 0.065f, 0.055f, 0.92f), new Color(0.33f, 0.29f, 0.22f), 6, 2);
        StyleBoxFlat over = Round(new Color(0.16f, 0.14f, 0.1f, 0.96f), s_gold, 6, 2);
        slot.AddThemeStyleboxOverride("normal", rest);
        slot.AddThemeStyleboxOverride("disabled", rest);
        slot.AddThemeStyleboxOverride("hover", over);
        slot.AddThemeStyleboxOverride("pressed", over);
        slot.Pressed += pressed;

        var picture = new TextureRect
        {
            Texture = item.Icon,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        picture.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        picture.OffsetLeft = 9;
        picture.OffsetTop = 5;
        picture.OffsetRight = -9;
        picture.OffsetBottom = -19;
        slot.AddChild(picture);

        var plate = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        StyleBoxFlat dark = Round(new Color(0.02f, 0.02f, 0.02f, 0.8f), new Color(0, 0, 0, 0), 4, 0);
        dark.ContentMarginLeft = dark.ContentMarginRight = 2;
        plate.AddThemeStyleboxOverride("panel", dark);
        var count = new Label
        {
            Text = SlotCount(qty),
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipText = true,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        count.AddThemeFontSizeOverride("font_size", 12);
        count.AddThemeColorOverride("font_color", new Color("E2DBCD"));
        plate.AddChild(count);
        plate.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        plate.OffsetLeft = 3;
        plate.OffsetRight = -3;
        plate.OffsetTop = -19;
        plate.OffsetBottom = -3;
        slot.AddChild(plate);
        return WithItemTip(slot, item);
    }

    private void StartStoreAct(bool take, string what)
    {
        _storeAct = (take, what);
        _storeAmount = 1;
        RebuildMarket();
        if (_page.GetParent() is ScrollContainer scroll) scroll.ScrollVertical = 0;
    }

    /// <summary>The "how many" panel for putting in or taking out. False when what it was for is gone.</summary>
    private bool BuildStoreAmount(Game game, GuildInfo guild, StorageService storage, StoreView store, bool take, string what)
    {
        bool gold = what == StoreGold;
        Item? item = gold ? null : BankAccess.FindItem(game, what);
        if (gold ? !store.HoldsGold : item == null) return false;

        long most = gold
            ? take ? store.Gold : BankAccess.GoldBalance(game)
            : take ? Math.Min(store.Items.FirstOrDefault(i => i.Item == what)?.Qty ?? 0, int.MaxValue) : BankAccess.Owned(game, item!);
        if (most < 1) return false;
        _storeAmount = Math.Clamp(_storeAmount, 1, most);

        string noun = gold ? "gold" : BankAccess.Name(item!, 2);
        _page.AddChild(Heading(take ? "Take " + noun + " out of the " + store.Name : "Put " + noun + " in the " + store.Name));
        Control icon = IconRect(gold ? BankAccess.Gold(game)?.Icon : item!.Icon, 28);
        Label about = Text(take
            ? "The " + store.Name + " has " + most.ToString("N0") + ". " + (gold ? "It goes straight to your gold." : OwnedText(game, item!))
            : "You have " + most.ToString("N0") + ". Once stored it belongs to the guild: any member allowed to use Shared Storage can take it out.");
        Control line = Row(icon, Grow(about));
        _page.AddChild(gold ? line : WithItemTip(line, item!));

        SpinBox amount = Number("The amount", 1, most, _storeAmount, v => _storeAmount = (long)v);
        Button go = Action(take ? "Take out" : "Put in", "TexturedActionButtonGreen8x", () =>
        {
            if (!CommitNumbers()) return;
            if (take)
            {
                if (gold) storage.TakeGold(guild.Id, store, _storeAmount);
                else storage.TakeItem(guild.Id, store, what, _storeAmount);
            }
            else if (gold) storage.PutGold(game, guild.Id, store, _storeAmount);
            else storage.PutItem(game, guild.Id, store, item!, (int)_storeAmount);
            _storeAct = null;
            RebuildMarket();
        });
        Button back = Action("Cancel", "TexturedButton8x", () =>
        {
            _storeAct = null;
            RebuildMarket();
        });
        go.CustomMinimumSize = back.CustomMinimumSize = new Vector2(120, 36);
        go.Disabled = storage.Busy;
        _page.AddChild(Row(Short("How many"), amount, SetTo("All", amount, most, "All " + most.ToString("N0") + "."), Grow(new Control()), go, back));
        return true;
    }

    /// <summary>The items in my bank that belong in this building.</summary>
    private void BuildStorePicker(Game game, StoreView store, StorageView view)
    {
        List<BankItem> fits = BankAccess.Items(game)
            .Where(b => !b.Locked && StorageService.StoreFor(b.Item) == store.Id)
            .OrderBy(b => BankAccess.Name(b.Item), StringComparer.OrdinalIgnoreCase)
            .ToList();
        _page.AddChild(Text("Pick an item from your bank. The " + store.Name + " takes: " + store.Text.TrimEnd('.').ToLowerInvariant()
            + ". Locked items and gear you are wearing are left out."));
        if (fits.Count == 0)
        {
            _page.AddChild(Text("Nothing in your bank belongs in the " + store.Name + "."));
            return;
        }
        HFlowContainer grid = SlotGrid();
        foreach (BankItem entry in fits.Take(240))
        {
            string id = entry.Item.Id;
            grid.AddChild(ItemSlot(entry.Item, entry.Quantity, false, () => StartStoreAct(false, id)));
        }
        _page.AddChild(grid);
        if (fits.Count > 240) _page.AddChild(Text("Showing 240 of " + fits.Count + "."));
    }

    /// <summary>Who put in and took out what lately, newest first.</summary>
    private void BuildStorageLog(Game game, StorageView view)
    {
        if (view.Log.Count == 0) return;
        _page.AddChild(new HSeparator());
        bool open = _groundsOpen.GetValueOrDefault("storage:log");
        _page.AddChild(Fold(open, "Recent activity  (" + view.Log.Count + ")", 15, "storage:log"));
        if (!open) return;
        foreach (StorageLogLine line in view.Log)
        {
            string building = view.Stores.FirstOrDefault(s => s.Id == line.Store)?.Name ?? line.Store;
            string what = line.Gold > 0
                ? line.Gold.ToString("N0") + " gold"
                : line.Qty.ToString("N0") + " " + (BankAccess.FindItem(game, line.Item) is Item item
                    ? BankAccess.Name(item, (int)Math.Min(line.Qty, int.MaxValue)) : LocalId(line.Item));
            string who = line.PlayerId == _service.SteamId ? "You" : line.Name;
            Label row = Hint(who + (line.Take ? " took " + what + " out of the " : " put " + what + " in the ") + building + ".");
            if (line.Take) row.Modulate = new Color(1f, 0.82f, 0.7f, 0.8f);
            _page.AddChild(row);
        }
    }
}
