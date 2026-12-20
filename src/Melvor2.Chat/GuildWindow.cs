using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.GameMenus;
using GamesByMalcs.Melvor2.InfoIcons;
using GamesByMalcs.Melvor2.Localization;
using GamesByMalcs.Melvor2.UIServices;
using Godot;
using Melvor2.Chat.GameState;
using Melvor2.Chat.Guilds;
using Steamworks;

namespace Melvor2.Chat;

/// <summary>
/// The Guild window: a full-screen dimmed backdrop with a framed window in the middle, styled after the game's
/// Mastery Guild window. Left: your guilds, invites and actions. Right: the selected guild with a Members tab
/// (everyone), a Manage tab (owner and officers, including the guild's custom tiers), a Marketplace tab (GuildWindow.Market.cs) and a
/// Storage tab (GuildWindow.Storage.cs), or the
/// create / find screens.
/// Lists are rebuilt from GuildService state whenever it changes.
/// </summary>
internal sealed partial class GuildWindow
{
    private enum Mode { Empty, Guild, Create, Find, Profile, Options, Look }

    /// <summary>The pages of the Manage tab. Settings and Features are the owner's alone.</summary>
    private enum ManagePage { People, Tiers, Settings, Features }
    private ManagePage _managePage;

    private readonly GameView _gameView;
    private readonly GuildService _service;
    private readonly PanelContainer _backdrop;
    private readonly VBoxContainer _left;
    private readonly VBoxContainer _leftFooter;
    private readonly HBoxContainer _tabs;
    private readonly Button _membersButton;
    private readonly Button _manageButton;
    private readonly VBoxContainer _page;
    private readonly Label _status;

    private Mode _mode = Mode.Empty;
    private string? _guildId;
    private bool _manage;
    private bool _rebuildPending;
    private double _sinceDetail;
    private string _testerCode = "";
    /// <summary>The owner unticked the Marketplace and is being asked to confirm, because items are returned.</summary>
    private bool _marketOffAsk;

    // Text typed into forms survives list rebuilds.
    private string _createName = "";
    private string _createDescription = "";
    private string _query = "";
    private string _settingsName = "";

    /// <summary>Manage tab: the name typed for a new tier, and names being edited, by tier id.</summary>
    private string _newTier = "";
    private readonly Dictionary<string, string> _tierNames = new();
    private string _settingsDescription = "";
    private List<SearchHit>? _hits;

    // Profile page state.
    private MemberInfo? _profileMember;
    private ProfileData? _profile;
    private bool _profileLoading;

    public bool IsOpen => GodotObject.IsInstanceValid(_backdrop) && _backdrop.Visible;

    public GuildWindow(GameView gameView, NativeStyle style, GuildService service)
    {
        _gameView = gameView;
        _service = service;

        _backdrop = new PanelContainer
        {
            Name = "Melvor2GuildWindow",
            Visible = false,
            ZIndex = 3, // Same layer as the game's own popups, above the header and footer.
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        _backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        if (style.Backdrop != null) _backdrop.AddThemeStyleboxOverride("panel", style.Backdrop);
        _backdrop.GuiInput += OnBackdropInput;

        var center = new CenterContainer();
        _backdrop.AddChild(center);

        // Same stacking the game uses: frame, then title plaque and close button overlapping its top edge.
        var window = new MarginContainer();
        var frame = new PanelContainer { CustomMinimumSize = new Vector2(1040, 660) };
        if (style.WindowFrame != null) frame.AddThemeStyleboxOverride("panel", style.WindowFrame);
        window.AddChild(frame);
        window.AddChild(style.MakeWindowTitle("Guilds"));
        window.AddChild(style.MakeCloseButton(Close));
        center.AddChild(window);

        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 6);
        frame.AddChild(rows);

        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 8);
        rows.AddChild(columns);

        _status = new Label { Text = "", AutowrapMode = TextServer.AutowrapMode.WordSmart, HorizontalAlignment = HorizontalAlignment.Center };
        rows.AddChild(_status);

        // The guild list scrolls; the footer stays pinned to the bottom of the column.
        _left = new VBoxContainer();
        _left.AddThemeConstantOverride("separation", 6);
        _leftFooter = new VBoxContainer();
        _leftFooter.AddThemeConstantOverride("separation", 6);
        var leftColumn = new VBoxContainer { CustomMinimumSize = new Vector2(290, 0) };
        leftColumn.AddThemeConstantOverride("separation", 6);
        leftColumn.AddChild(Scroll(_left));
        leftColumn.AddChild(_leftFooter);
        columns.AddChild(style.MakeSection("Your Guilds", leftColumn));

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(640, 0) };
        right.AddThemeConstantOverride("separation", 8);
        _tabs = new HBoxContainer();
        _tabs.AddThemeConstantOverride("separation", 4);
        var group = new ButtonGroup();
        _membersButton = TabButton("Members", group);
        _manageButton = TabButton("Manage", group);
        _marketButton = TabButton("Marketplace", group);
        _storageButton = TabButton("Storage", group);
        _groundsButton = TabButton("Guild Grounds", group);
        _raidsButton = TabButton("Raids", group);
        _membersButton.Pressed += () => { _manage = false; _market = false; _grounds = false; _raids = false; _storage = false; RebuildPage(); };
        _manageButton.Pressed += () => { _manage = true; _market = false; _grounds = false; _raids = false; _storage = false; RefreshDetail(); RebuildPage(); };
        _raidsButton.Pressed += OpenRaidsTab;
        _marketButton.Pressed += OpenMarketTab;
        _storageButton.Pressed += OpenStorageTab;
        _groundsButton.Pressed += OpenGroundsTab;
        _tabs.AddChild(_membersButton);
        _tabs.AddChild(_manageButton);
        _tabs.AddChild(_marketButton);
        _tabs.AddChild(_storageButton);
        _tabs.AddChild(_groundsButton);
        _tabs.AddChild(_raidsButton);
        // Spread the tabs evenly across the panel.
        foreach (Button tab in new[] { _membersButton, _manageButton, _marketButton, _storageButton, _groundsButton, _raidsButton })
        {
            tab.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            tab.CustomMinimumSize = new Vector2(96, 36);
        }
        right.AddChild(_tabs);

        _page = new VBoxContainer();
        _page.AddThemeConstantOverride("separation", 6);
        right.AddChild(Scroll(_page));

        Control rightSection = style.MakeSection("Guild", right);
        rightSection.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        columns.AddChild(rightSection);

        gameView.AddChild(_backdrop);

        service.Changed += OnServiceChanged;
        service.Notice += OnNotice;
        ModEntry.Boost.Changed += OnServiceChanged; // The bonus line and Join buttons depend on it.
        ModEntry.Fight.Changed += OnServiceChanged;
        if (ModEntry.Market != null)
        {
            ModEntry.Market.Changed += OnServiceChanged;
            ModEntry.Market.Notice += OnNotice;
        }
        if (ModEntry.Storage != null)
        {
            ModEntry.Storage.Changed += OnServiceChanged;
            ModEntry.Storage.Notice += OnNotice;
        }
        UpdateCheck.Changed += OnServiceChanged;
        if (ModEntry.Grounds != null)
        {
            ModEntry.Grounds.Changed += OnServiceChanged;
            ModEntry.Grounds.Notice += OnNotice;
        }
        if (ModEntry.Raids != null)
        {
            ModEntry.Raids.Changed += OnServiceChanged;
            ModEntry.Raids.Notice += OnNotice;
        }
        _backdrop.TreeExiting += () =>
        {
            if (ModEntry.Raids != null)
            {
                ModEntry.Raids.Changed -= OnServiceChanged;
                ModEntry.Raids.Notice -= OnNotice;
            }
            if (ModEntry.Market != null)
            {
                ModEntry.Market.Changed -= OnServiceChanged;
                ModEntry.Market.Notice -= OnNotice;
            }
            if (ModEntry.Storage != null)
            {
                ModEntry.Storage.Changed -= OnServiceChanged;
                ModEntry.Storage.Notice -= OnNotice;
            }
            UpdateCheck.Changed -= OnServiceChanged;
            if (ModEntry.Grounds != null)
            {
                ModEntry.Grounds.Changed -= OnServiceChanged;
                ModEntry.Grounds.Notice -= OnNotice;
            }
            service.Changed -= OnServiceChanged;
            service.Notice -= OnNotice;
            ModEntry.Boost.Changed -= OnServiceChanged;
            ModEntry.Fight.Changed -= OnServiceChanged;
        };
        Rebuild();
    }

    public void Open()
    {
        if (!GodotObject.IsInstanceValid(_backdrop)) return;
        _gameView.CloseExclusiveModals();
        _backdrop.Visible = true;
        _status.Text = "";
        RefreshDetail();
        Rebuild();
    }

    public void Close()
    {
        HideItemTip();
        if (GodotObject.IsInstanceValid(_backdrop)) _backdrop.Visible = false;
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    /// <summary>Call every frame while a save is loaded.</summary>
    public void Tick(double delta)
    {
        if (!IsOpen) return;
        if (_rebuildPending && !TypingInside()) Rebuild();

        _sinceDetail += delta;
        if (_manage && _sinceDetail > 10) RefreshDetail();
        TickMarket(delta);
        TickStorage(delta);
        TickGrounds(delta);
        TickRaids(delta);
    }

    private void OnServiceChanged()
    {
        if (IsOpen) Rebuild();
    }

    private void OnNotice(string text)
    {
        if (GodotObject.IsInstanceValid(_status)) _status.Text = text;
    }

    private void RefreshDetail()
    {
        _sinceDetail = 0;
        GuildInfo? guild = _service.Find(_guildId);
        if (guild != null && guild.Rank != "member") _service.LoadDetail(guild.Id);
    }

    // ---- Building ----

    private void Rebuild()
    {
        if (!GodotObject.IsInstanceValid(_backdrop)) return;
        // Rebuilding would wipe a text box the player is typing in; wait until they leave it.
        if (TypingInside())
        {
            _rebuildPending = true;
            return;
        }
        _rebuildPending = false;

        if (_mode is Mode.Guild or Mode.Profile && _service.Find(_guildId) == null)
        {
            _mode = Mode.Empty;
            _guildId = null;
        }
        if (_mode == Mode.Empty && _service.Guilds.Count > 0) Select(_service.Guilds[0].Id, rebuild: false);

        RebuildLeft();
        RebuildPage();
    }

    private bool TypingInside()
    {
        Control? focus = _backdrop.GetViewport()?.GuiGetFocusOwner();
        return focus is LineEdit && _backdrop.IsAncestorOf(focus);
    }

    private void Select(string guildId, bool rebuild = true)
    {
        _mode = Mode.Guild;
        if (_guildId != guildId)
        {
            _guildId = guildId;
            _manage = false;
            _managePage = ManagePage.People;
            _marketOffAsk = false;
            _tabletStone = null;
            GuildInfo? guild = _service.Find(guildId);
            _settingsName = guild?.Name ?? "";
            _newTier = "";
            _tierNames.Clear();
            _settingsDescription = guild?.Description ?? "";
        }
        RefreshDetail();
        if (rebuild)
        {
            RebuildLeft();
            RebuildPage();
        }
    }

    private void RebuildLeft()
    {
        Clear(_left);
        Clear(_leftFooter);
        _leftFooter.AddChild(VersionLine());

        if (!_service.Enabled)
        {
            bool update = _service.NeedsConsent;
            _left.AddChild(Text(
                (update ? "Guilds now do more, so please read this again.\n\n" : "") +
                "Guilds use a small online server run by the person who shared this mod.\n\n" +
                "Enabling guilds sends your Steam ID and Steam name, the guilds you create or join, your guild " +
                "chat messages, what you are training or fighting right now, all your skill levels, your equipped " +
                "gear and, while you fight, your health, damage per second and combat level. Guild mates can see these, " +
                "and the portrait and name colour you pick under \"My look\", if you pick any.\n\n" +
                "It also turns on the party bonus: +5% XP for each guild mate who is online doing the exact same " +
                "action as you. In combat, guild mates fighting the same enemy also add part of their damage to " +
                "your fight: 15% of it, or 8% if they are more than 10 combat levels above you. The XP and loot " +
                "you earn that way stay on your character.\n\n" +
                "The guild marketplace moves real items and gold: listing an item takes it out of your bank, " +
                "buying takes your gold and gives you the item, and your listings and offers are visible to your " +
                "guild mates.\n\n" +
                "Shared Storage holds items and gold for the whole guild: what you put in leaves your bank and " +
                "belongs to the guild, any member allowed to use it can take it out, and guild mates can see who " +
                "put in and took out what.\n\n" +
                "Guild Grounds are tasks your guild works on together. For the things those tasks ask for, the mod " +
                "reports how many you did: monsters defeated, animals trapped, courses run, Thieving successes " +
                "and items you made, gathered, burned or buried, including while the game was closed. Items you donate there leave " +
                "your bank for good. Guild mates can see how much you contributed to each task. Each location the guild " +
                "finishes gives every member a small passive bonus for 30 days.\n\n" +
                "Guild raids are boss fights with your guild mates. Entering one sends your combat level, damage per " +
                "second, health, the level of your Raid Stone's skill and how much gold your character has earned " +
                "in its lifetime (the reward is a share of it). During the fight your game reports the damage you " +
                "deal and your health every couple of seconds; the others in the raid see them. Making a Raid " +
                "Stone takes the gems and ore out of your bank for good, and your stones and their bonuses are " +
                "visible to your guild. In a raid your character really fights the boss and can die, but the mod " +
                "switches the game's death penalty off for that fight.\n\n" +
                "To tell you when a newer version of the mod is out, the mod asks GitHub (where the mod is " +
                "downloaded from) for the latest version number every few hours. Nothing about you is sent with it.\n\n" +
                "It does not send your save or anything about your account. You can delete your guild data at any time."));
            if (!update)
            {
                _left.AddChild(Input(_testerCode, "Tester code (if you were given one)", 64, text => _testerCode = text));
            }
            Button enable = update
                ? Action("Accept and continue", "TexturedActionButtonGreen8x", _service.AcceptConsent)
                : Action("Enable Guilds", "TexturedActionButtonGreen8x", () => _service.Enable(_testerCode));
            enable.Disabled = _service.Busy || !_service.SteamReady;
            if (_service.Busy) enable.Text = "Connecting...";
            _left.AddChild(enable);
            return;
        }

        if (_service.Guilds.Count == 0) _left.AddChild(Text("You are not in a guild yet."));
        foreach (GuildInfo guild in _service.Guilds)
        {
            string id = guild.Id;
            Button button = Action(guild.Name + "  (" + RankLabel(guild.Id, guild.Rank, guild.Tier) + ")", "TexturedButton8x", () => Select(id));
            button.ToggleMode = true;
            button.ButtonPressed = _mode == Mode.Guild && _guildId == id;
            button.ClipText = true;
            _left.AddChild(button);
        }

        if (_service.Invites.Count > 0)
        {
            _left.AddChild(Heading("Invites"));
            foreach (InviteInfo invite in _service.Invites)
            {
                string id = invite.GuildId;
                _left.AddChild(Text(invite.GuildName + " (from " + invite.ByName + ")"));
                _left.AddChild(Row(
                    Action("Join", "TexturedActionButtonGreen8x", () => _service.AnswerInvite(id, true)),
                    Action("Decline", "TexturedButton8x", () => _service.AnswerInvite(id, false))));
            }
        }

        if (_service.MyRequests.Count > 0)
        {
            _left.AddChild(Heading("Waiting for approval"));
            foreach ((string guildId, string guildName) in _service.MyRequests)
            {
                string id = guildId;
                _left.AddChild(Row(Grow(Text(guildName)), Action("Cancel", "TexturedButton8x", () => _service.CancelJoin(id))));
            }
        }

        _left.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        _left.AddChild(Action("Create Guild", "TexturedActionButtonGreen8x", () => { _mode = Mode.Create; Rebuild(); }));
        _left.AddChild(Action("Find Guild", "TexturedButton8x", () => { _mode = Mode.Find; Rebuild(); }));

        Button testers = _service.Testers
            ? Action("Leave tester chat", "TexturedButton8x", () => _service.SetTesters(false))
            : Action("Join tester chat", "TexturedButton8x", () => _service.SetTesters(true));
        testers.TooltipText = _service.Testers
            ? "Stop seeing the \"Testers and bug reports\" channel in chat. What you already wrote there stays."
            : "Adds a \"Testers and bug reports\" channel to the chat window (F8), shared by everyone who joins it, in any guild or none. "
              + "Use it to talk about the mod and report bugs. Others see what you write there with your Steam name. "
              + "Messages are deleted after 14 days. You can leave at any time.";
        Button mine = Action("My features", "TexturedButton8x", () => { _mode = Mode.Options; Rebuild(); });
        mine.TooltipText = "Switch off the parts of the mod you do not want, such as Guild Grounds or the Marketplace. Only for you.";
        mine.ToggleMode = true;
        mine.ButtonPressed = _mode == Mode.Options;
        Button look = Action("My look", "TexturedButton8x", () => { _mode = Mode.Look; Rebuild(); });
        look.TooltipText = "Pick a portrait and a name colour for your guild mates to see.";
        look.ToggleMode = true;
        look.ButtonPressed = _mode == Mode.Look;
        _leftFooter.AddChild(look);
        _leftFooter.AddChild(mine);
        _leftFooter.AddChild(testers);
        _leftFooter.AddChild(Confirm("Delete my guild data", "TexturedButtonCancel8x", _service.DeleteMyData));
        // The version stays the last line of the column.
        _leftFooter.MoveChild(_leftFooter.GetChild(0), -1);
    }

    /// <summary>
    /// The version of the mod that is running, at the bottom of the left column. It turns yellow and says so
    /// when a newer version has been published (see UpdateCheck).
    /// </summary>
    private static Label VersionLine()
    {
        string? newer = UpdateCheck.Newer;
        Label line = Text(newer == null
            ? "Mod version " + ModEntry.Version
            : "Mod version " + ModEntry.Version + ". Version " + newer + " is out: close the game and run the install line again to update.");
        line.AddThemeFontSizeOverride("font_size", 13);
        line.HorizontalAlignment = HorizontalAlignment.Center;
        line.Modulate = newer == null ? new Color(1, 1, 1, 0.6f) : new Color(1f, 0.87f, 0.25f);
        line.MouseFilter = Control.MouseFilterEnum.Stop;
        line.TooltipText = newer == null
            ? "The version of the Guilds and Chat mod you are running."
            : "To update: close the game and run the install line from the mod's page again. Your guilds are kept.";
        return line;
    }

    private void RebuildPage()
    {
        Clear(_page);
        GuildInfo? guild = _mode is Mode.Guild or Mode.Profile ? _service.Find(_guildId) : null;
        _tabs.Visible = guild != null && _mode == Mode.Guild;

        if (!_service.Enabled)
        {
            _page.AddChild(Text("Enable guilds on the left to create or join one."));
            return;
        }

        switch (_mode)
        {
            case Mode.Create:
                BuildCreate();
                break;
            case Mode.Find:
                BuildFind();
                break;
            case Mode.Profile when guild != null && _profileMember != null:
                BuildProfile(guild);
                break;
            case Mode.Options:
                BuildOptions();
                break;
            case Mode.Look:
                BuildLook();
                break;
            case Mode.Guild when guild != null:
                _manageButton.Text = guild.Rank == "owner" ? "Owner" : "Manage";
                // A tab only shows while its feature is on, for this guild and for me.
                _marketButton.Visible = _service.FeatureOn(guild.Id, Features.Market);
                _storageButton.Visible = _service.FeatureOn(guild.Id, Features.Storage);
                _groundsButton.Visible = _service.FeatureOn(guild.Id, Features.Grounds);
                // The Raids tab also stays while I am in a raid or have a result to read.
                _raidsButton.Visible = _service.FeatureOn(guild.Id, Features.Raids) || ModEntry.Raids?.Current != null || ModEntry.Raids?.Result != null;
                if (!_marketButton.Visible) _market = _selling = false;
                if (!_groundsButton.Visible) _grounds = false;
                if (!_storageButton.Visible) _storage = false;
                if (!_raidsButton.Visible) _raids = false;
                _membersButton.SetPressedNoSignal(!_manage && !_market && !_grounds && !_raids && !_storage);
                _storageButton.SetPressedNoSignal(_storage);
                _raidsButton.SetPressedNoSignal(_raids);
                _manageButton.SetPressedNoSignal(_manage);
                _marketButton.SetPressedNoSignal(_market);
                _groundsButton.SetPressedNoSignal(_grounds);
                if (_raids) BuildRaids(guild);
                else if (_grounds) BuildGrounds(guild);
                else if (_storage) BuildStorage(guild);
                else if (_market) BuildMarket(guild);
                else if (_manage) BuildManage(guild);
                else BuildMembers(guild);
                break;
            default:
                _page.AddChild(Text("Create a guild, or find one to join."));
                break;
        }
    }

    private void BuildMembers(GuildInfo guild)
    {
        _page.AddChild(Heading(guild.Name));
        if (guild.Description.Length > 0) _page.AddChild(Text(guild.Description));
        AddGuildLevel(guild);
        AddBonusLine();
        if (_service.MyTier(guild.Id) is GuildTier mine)
        {
            List<string> lacks = Features.GuildWide.Where(f => mine.Off.Contains(f.Id)).Select(f => f.Name).ToList();
            _page.AddChild(Hint("Your tier in this guild is " + mine.Name + (lacks.Count == 0
                ? ". It can use everything the guild has switched on."
                : ". It does not include: " + string.Join(", ", lacks) + ". The owner and officers decide what each tier can use.")));
        }

        List<MemberInfo> members = MembersOf(guild);
        int online = members.Count(IsOnline);
        _page.AddChild(Heading("Members (" + members.Count + ", " + online + " online)"));
        foreach (MemberInfo member in members)
        {
            bool isOnline = IsOnline(member);
            Label dot = Text("●");
            dot.Modulate = isOnline ? new Color(0.35f, 0.85f, 0.35f) : new Color(0.45f, 0.45f, 0.45f);
            // The name opens the member's profile.
            MemberInfo shown = member;
            Button name = Action(member.Name + (member.Id == _service.SteamId ? " (you)" : ""), "TexturedButton8x", () => OpenProfile(shown));
            name.CustomMinimumSize = new Vector2(220, 32);
            name.ClipText = true;
            name.TooltipText = "View profile";
            Looks.Tint(name, Looks.ColorOf(_service, member));
            Label rank = Text(RankLabel(guild.Id, member.Rank, member.Tier));
            rank.CustomMinimumSize = new Vector2(110, 0);
            _page.AddChild(Row(dot, PortraitOf(member, 32), name, rank, Grow(ActivityControl(member, isOnline))));
        }

        _page.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        if (guild.Rank == "owner")
        {
            _page.AddChild(Text("As owner you cannot leave. Transfer ownership or disband the guild on the Owner tab."));
        }
        else
        {
            string id = guild.Id;
            _page.AddChild(Row(Confirm("Leave guild", "TexturedButtonCancel8x", () => _service.Leave(id))));
        }
    }

    private void BuildManage(GuildInfo guild)
    {
        string id = guild.Id;
        if (guild.Rank == "member")
        {
            _page.AddChild(Text("Only the owner and officers can manage this guild."));
            return;
        }
        bool owner = guild.Rank == "owner";
        List<PendingInfo> requests = _service.JoinRequests.GetValueOrDefault(id) ?? new List<PendingInfo>();

        // One page at a time, so nothing is a long scroll away.
        var pages = new List<(ManagePage Page, string Name)>
        {
            (ManagePage.People, requests.Count > 0 ? "People (" + requests.Count + ")" : "People"),
            (ManagePage.Tiers, "Tiers"),
        };
        if (owner)
        {
            pages.Add((ManagePage.Settings, "Settings"));
            pages.Add((ManagePage.Features, "Features"));
        }
        if (pages.All(p => p.Page != _managePage)) _managePage = ManagePage.People;
        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 6);
        foreach ((ManagePage page, string label) in pages)
        {
            ManagePage target = page;
            Button button = Action(label, _managePage == page ? "TexturedActionButtonGreen8x" : "TexturedButton8x", () =>
            {
                _managePage = target;
                RebuildMarket();
            });
            button.CustomMinimumSize = new Vector2(130, 36);
            bar.AddChild(button);
        }
        _page.AddChild(bar);
        _page.AddChild(new HSeparator());

        switch (_managePage)
        {
            case ManagePage.Tiers:
                BuildTiers(guild);
                return;
            case ManagePage.Settings:
                BuildGuildSettings(guild);
                return;
            case ManagePage.Features:
                BuildGuildFeatures(guild);
                return;
        }

        _page.AddChild(Heading("Join requests"));
        if (requests.Count == 0) _page.AddChild(Text("No requests."));
        foreach (PendingInfo request in requests)
        {
            string player = request.PlayerId;
            _page.AddChild(Row(Grow(Text(request.Name)),
                Action("Accept", "TexturedActionButtonGreen8x", () => _service.AnswerRequest(id, player, true)),
                Action("Decline", "TexturedButton8x", () => _service.AnswerRequest(id, player, false))));
        }

        _page.AddChild(Heading("Invite a Steam friend"));
        var friends = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None };
        List<(string Id, string Name)> friendList = SteamFriendList();
        foreach ((string _, string friendName) in friendList) friends.AddItem(friendName);
        Button inviteButton = Action("Invite", "TexturedButton8x", () =>
        {
            if (friends.Selected >= 0 && friends.Selected < friendList.Count) _service.Invite(id, friendList[friends.Selected].Id);
        });
        inviteButton.Disabled = friendList.Count == 0;
        _page.AddChild(Row(friends, inviteButton));
        _page.AddChild(Text("Your friend needs the mod with guilds enabled before they can be invited."));

        List<PendingInfo> invites = _service.SentInvites.GetValueOrDefault(id) ?? new List<PendingInfo>();
        if (invites.Count > 0)
        {
            _page.AddChild(Heading("Invites sent"));
            foreach (PendingInfo invite in invites)
            {
                string player = invite.PlayerId;
                _page.AddChild(Row(Grow(Text(invite.Name)), Action("Cancel", "TexturedButton8x", () => _service.AnswerRequest(id, player, false))));
            }
        }

        _page.AddChild(Heading("Members"));
        IReadOnlyList<GuildTier> tiers = _service.TiersOf(id);
        foreach (MemberInfo member in MembersOf(guild))
        {
            string player = member.Id;
            Label who = Text(member.Name + "  -  " + RankLabel(id, member.Rank, member.Tier));
            Looks.Tint(who, Looks.ColorOf(_service, member));
            var row = new List<Control> { Grow(who) };
            bool self = player == _service.SteamId;
            if (!self && member.Rank == "member" && tiers.Count > 0) row.Add(TierPicker(id, member, tiers));
            if (!self && owner)
            {
                row.Add(member.Rank == "officer"
                    ? Action("Demote", "TexturedButton8x", () => _service.SetRank(id, player, "member"))
                    : Action("Promote", "TexturedButton8x", () => _service.SetRank(id, player, "officer")));
                row.Add(Confirm("Make owner", "TexturedButton8x", () => _service.Transfer(id, player)));
            }
            if (!self && (owner || member.Rank == "member"))
            {
                row.Add(Confirm("Kick", "TexturedButtonCancel8x", () => _service.Kick(id, player)));
            }
            _page.AddChild(Row(row.ToArray()));
        }

    }

    /// <summary>Owner only: the guild's name and description, and disbanding it.</summary>
    private void BuildGuildSettings(GuildInfo guild)
    {
        string id = guild.Id;
        _page.AddChild(Heading("Guild settings"));
        LineEdit name = Input(_settingsName, "Guild name", 24, text => _settingsName = text);
        LineEdit description = Input(_settingsDescription, "Description", 200, text => _settingsDescription = text);
        _page.AddChild(name);
        _page.AddChild(description);
        _page.AddChild(Row(
            Action("Save", "TexturedActionButtonGreen8x", () => _service.Update(id, _settingsName.Trim(), _settingsDescription.Trim())),
            Confirm("Disband guild", "TexturedButtonCancel8x", () => _service.Disband(id))));
    }

    /// <summary>The box beside a member on the Manage tab that puts them in a tier, or back to plain member.</summary>
    private OptionButton TierPicker(string guildId, MemberInfo member, IReadOnlyList<GuildTier> tiers)
    {
        var picker = new OptionButton
        {
            CustomMinimumSize = new Vector2(150, 36),
            FocusMode = Control.FocusModeEnum.None,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            TooltipText = "The tier this member is in. \"Member\" is no tier: everything the guild has switched on.",
        };
        picker.AddItem("Member");
        foreach (GuildTier tier in tiers) picker.AddItem(tier.Name);
        int current = 0;
        for (int i = 0; i < tiers.Count; i++) if (tiers[i].Id == member.Tier) current = i + 1;
        picker.Selected = current;
        string player = member.Id;
        picker.ItemSelected += index =>
        {
            string tierId = index >= 1 && index <= tiers.Count ? tiers[(int)index - 1].Id : "";
            if (tierId != member.Tier) _service.SetTier(guildId, player, tierId);
        };
        return picker;
    }

    /// <summary>Owner and officers: the guild's custom tiers and what each may use (see GuildTier).</summary>
    private void BuildTiers(GuildInfo guild)
    {
        string id = guild.Id;
        _page.AddChild(Heading("Tiers"));
        if (!_service.TiersKnown)
        {
            _page.AddChild(Text("The guild server does not have tiers yet."));
            return;
        }
        IReadOnlyList<GuildTier> tiers = _service.TiersOf(id);
        _page.AddChild(Text("Make up to " + GuildService.MaxTiers + " tiers for your members, such as Recruit or Veteran, and untick what "
            + "a tier may not use. Put a member in a tier with the box beside their name on the People page. Members in no tier, "
            + "officers and the owner can use everything the guild has switched on."));

        List<MemberInfo> members = _service.Members.GetValueOrDefault(id) ?? new List<MemberInfo>();
        foreach (GuildTier tier in tiers)
        {
            GuildTier shown = tier;
            int count = members.Count(m => m.Rank == "member" && m.Tier == shown.Id);
            LineEdit name = Input(_tierNames.GetValueOrDefault(tier.Id) ?? tier.Name, "Tier name", 16, text => _tierNames[shown.Id] = text);
            _page.AddChild(Row(Grow(name),
                Action("Rename", "TexturedButton8x", () =>
                {
                    string wanted = (_tierNames.GetValueOrDefault(shown.Id) ?? shown.Name).Trim();
                    name.ReleaseFocus();
                    if (wanted.Length > 0 && wanted != shown.Name) _service.RenameTier(id, shown.Id, wanted);
                }),
                Confirm("Delete tier", "TexturedButtonCancel8x", () =>
                {
                    _tierNames.Remove(shown.Id);
                    name.ReleaseFocus();
                    _service.DeleteTier(id, shown.Id);
                })));
            _page.AddChild(Hint(count == 0 ? "Nobody is in this tier." : count == 1 ? "1 member is in this tier." : count + " members are in this tier."));

            var grid = new GridContainer { Columns = 3 };
            grid.AddThemeConstantOverride("h_separation", 12);
            foreach (Feature feature in Features.GuildWide)
            {
                Feature f = feature;
                bool guildHas = _service.GuildAllows(id, f.Id);
                CheckBox box = Check(f.Name + (guildHas ? "" : " (off for the guild)"), !tier.Off.Contains(f.Id),
                    value => _service.SetTierFeature(id, shown, f, value));
                box.CustomMinimumSize = new Vector2(190, 28);
                box.TooltipText = guildHas
                    ? "Unticked: members in this tier cannot use " + f.Name + " in this guild."
                    : f.Name + " is switched off for the whole guild, so nobody can use it whatever is ticked here.";
                grid.AddChild(box);
            }
            _page.AddChild(grid);
            _page.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
        }

        if (tiers.Count >= GuildService.MaxTiers)
        {
            _page.AddChild(Hint("This guild has all " + GuildService.MaxTiers + " tiers. Delete one to make another."));
            return;
        }
        LineEdit fresh = Input(_newTier, "New tier name (2 to 16 letters, numbers, spaces, - and _)", 16, text => _newTier = text);
        void Add()
        {
            string wanted = _newTier.Trim();
            fresh.ReleaseFocus();
            if (wanted.Length == 0) return;
            _service.AddTier(id, wanted, ok => { if (ok) _newTier = ""; });
        }
        fresh.TextSubmitted += _ => Add();
        _page.AddChild(Row(Grow(fresh), Action("Add tier", "TexturedActionButtonGreen8x", Add)));
    }

    /// <summary>Owner only: the parts of the mod this guild uses (see Features).</summary>
    private void BuildGuildFeatures(GuildInfo guild)
    {
        string id = guild.Id;
        _page.AddChild(Heading("Features"));
        if (_service.Catalogue.Count == 0)
        {
            _page.AddChild(Text("The guild server cannot switch features yet."));
            return;
        }
        _page.AddChild(Text("Untick what this guild does not want. It is then off for every member. "
            + "Members can also switch things off just for themselves, under \"My features\"."));

        foreach (GuildFeature feature in _service.Catalogue)
        {
            GuildFeature shown = feature;
            bool on = _service.GuildAllows(id, feature.Id);
            _page.AddChild(Check(feature.Name, on, value =>
            {
                // Closing the marketplace sends items back, so it asks first.
                if (shown.Id == Features.Market && !value)
                {
                    _marketOffAsk = true;
                    RebuildMarket();
                    return;
                }
                _service.SetFeature(id, shown.Id, shown.Name, value);
            }));
            if (feature.Text.Length > 0) _page.AddChild(Hint(feature.Text));

            if (feature.Id == Features.Market && on && _marketOffAsk)
            {
                _page.AddChild(Row(
                    Grow(Text("Every item listed in this guild goes back to its seller, and open offers are removed.")),
                    Action("Turn it off", "TexturedButtonCancel8x", () =>
                    {
                        _marketOffAsk = false;
                        _service.SetFeature(id, shown.Id, shown.Name, false);
                    }),
                    Action("Keep it on", "TexturedButton8x", () => { _marketOffAsk = false; RebuildMarket(); })));
            }

            if (feature.Parts.Count == 0 || !on) continue;
            string key = "feature:" + feature.Id;
            bool open = _groundsOpen.GetValueOrDefault(key);
            int off = feature.Parts.Count(part => !_service.GuildAllows(id, Features.Part(feature.Id, part.Id)));
            _page.AddChild(Fold(open, feature.PartsName + (off == 0 ? "  (all on)" : "  (" + off + " off)"), 15, key));
            if (!open) continue;
            foreach (IGrouping<string, FeaturePart> group in feature.Parts.GroupBy(part => part.Group))
            {
                if (group.Key.Length > 0) _page.AddChild(Hint(group.Key));
                var grid = new GridContainer { Columns = 3 };
                grid.AddThemeConstantOverride("h_separation", 12);
                foreach (FeaturePart part in group)
                {
                    string partKey = Features.Part(feature.Id, part.Id);
                    string partName = part.Name;
                    Button box = Check(part.Name, _service.GuildAllows(id, partKey), value => _service.SetFeature(id, partKey, partName, value));
                    box.CustomMinimumSize = new Vector2(190, 28);
                    grid.AddChild(box);
                }
                _page.AddChild(grid);
            }
        }
    }

    /// <summary>The parts of the mod I use myself, whatever my guilds allow (see Features).</summary>
    private void BuildOptions()
    {
        _page.AddChild(Heading("My features"));
        _page.AddChild(Text("Untick the parts of the mod you do not want. This is only for you, on this PC: "
            + "your guilds and guild mates are not affected, and you can switch anything back on at any time."));
        foreach (Feature feature in Features.All)
        {
            string id = feature.Id;
            _page.AddChild(Check(feature.Name, !_service.Mine.IsOff(id), value =>
            {
                _service.Mine.Set(id, value);
                RebuildMarket();
            }));
            _page.AddChild(Hint(feature.Hint));
            List<string> tiered = _service.Guilds.Where(g => _service.TierBlocks(g.Id, id)).Select(g => g.Name).ToList();
            List<string> closed = _service.Guilds.Where(g => !_service.GuildAllows(g.Id, id) && !_service.TierBlocks(g.Id, id)).Select(g => g.Name).ToList();
            if (closed.Count > 0) _page.AddChild(Hint("Switched off by the owner in: " + string.Join(", ", closed) + "."));
            if (tiered.Count > 0) _page.AddChild(Hint("Not included in your tier in: " + string.Join(", ", tiered) + "."));
        }
    }

    private void BuildCreate()
    {
        _page.AddChild(Heading("Create a guild"));
        _page.AddChild(Text("Name: 3 to 24 characters (letters, numbers, spaces, - and _)."));
        _page.AddChild(Input(_createName, "Guild name", 24, text => _createName = text));
        _page.AddChild(Input(_createDescription, "Description (optional)", 200, text => _createDescription = text));
        _page.AddChild(Row(
            Action("Create", "TexturedActionButtonGreen8x", () =>
            {
                string name = _createName.Trim();
                _service.CreateGuild(name, _createDescription.Trim(), ok =>
                {
                    if (!ok) return;
                    _createName = _createDescription = "";
                    _mode = Mode.Empty; // Rebuild selects the new guild once the list arrives.
                    _guildId = null;
                });
            }),
            Action("Cancel", "TexturedButton8x", () => { _mode = Mode.Empty; Rebuild(); })));
    }

    private void BuildFind()
    {
        _page.AddChild(Heading("Find a guild"));
        LineEdit query = Input(_query, "Search by name (leave empty to list guilds)", 24, text => _query = text);
        query.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        void Search() => _service.Search(_query.Trim(), hits =>
        {
            _hits = hits;
            if (_mode == Mode.Find) Rebuild();
        });
        query.TextSubmitted += _ => { query.ReleaseFocus(); Search(); };
        _page.AddChild(Row(query, Action("Search", "TexturedButton8x", Search)));

        if (_hits == null) return;
        if (_hits.Count == 0) _page.AddChild(Text("No guilds found."));
        foreach (SearchHit hit in _hits)
        {
            string id = hit.Id;
            Control action;
            // Not Text(): a wrapping label beside one that grows gets no width, wraps letter by letter and
            // makes the row several lines tall.
            if (_service.Find(id) != null) action = Short("Member");
            else if (_service.MyRequests.Any(r => r.GuildId == id)) action = Short("Requested");
            else action = Action("Ask to join", "TexturedButton8x", () => _service.RequestJoin(id));

            // Each guild in its own box, so one guild's description does not run into the next guild's name.
            var words = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            words.AddThemeConstantOverride("separation", 2);
            words.AddChild(Text(hit.Name + "  (" + hit.MemberCount + (hit.MemberCount == 1 ? " member)" : " members)")));
            if (hit.Description.Length > 0) words.AddChild(Hint(hit.Description));
            action.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

            var box = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            StyleBoxFlat frame = Round(new Color(0.1f, 0.09f, 0.07f, 0.9f), new Color(0.4f, 0.35f, 0.27f), 6, 2);
            frame.ContentMarginLeft = frame.ContentMarginRight = 10;
            frame.ContentMarginTop = frame.ContentMarginBottom = 8;
            box.AddThemeStyleboxOverride("panel", frame);
            box.AddChild(Row(words, action));
            _page.AddChild(box);
        }
    }

    // ---- Profile, join and party bonus ----

    /// <summary>The guild's level with its XP bar, on the guild's main page.</summary>
    private void AddGuildLevel(GuildInfo guild)
    {
        if (!_service.Levels.TryGetValue(guild.Id, out GuildLevel? level)) return;
        Label name = Short("Guild level " + level.Level);
        name.AddThemeFontSizeOverride("font_size", 17);
        name.Modulate = new Color(0.95f, 0.8f, 0.4f);
        var bar = new ProgressBar
        {
            MinValue = 0, MaxValue = Math.Max(1, level.Need), Value = level.Need > 0 ? Math.Min(level.Xp, level.Need) : 1, ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 12), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        Label xp = Short(level.Need > 0 ? level.Xp.ToString("N0") + " / " + level.Need.ToString("N0") + " XP" : "Highest level");
        xp.Modulate = new Color(1, 1, 1, 0.65f);
        _page.AddChild(Row(name, bar, xp));
        _page.AddChild(Hint("The guild earns XP when members are rewarded for a raid, and while members train or fight together: "
            + "doing the same action as a guild mate who is online. The more of you together, the more XP each earns. Playing alone earns none. "
            + "Every 5 levels add 1% to raid gold, and the Shared Storage buildings open by guild level."));
    }

    private void AddBonusLine()
    {
        PartyBoost boost = ModEntry.Boost;
        if (!boost.Active) return;
        string text = "Party bonus active: " + boost.PercentText + " " + boost.SkillName + " XP with " + boost.PartnerName + ".";
        double dps = ModEntry.Fight.BonusDps;
        if (dps > 0) text += " They add " + Math.Round(dps) + " damage per second to your fight.";
        Label line = Text(text);
        line.Modulate = new Color(0.45f, 0.9f, 0.45f);
        _page.AddChild(line);
    }

    /// <summary>
    /// What a member is doing. If it is something the local character could do too, it is a Join button;
    /// otherwise plain text with the reason in the tooltip.
    /// </summary>
    private Control ActivityControl(MemberInfo member, bool online)
    {
        if (!online || !member.HasAction || member.Id == _service.SteamId)
        {
            var plain = new HBoxContainer();
            plain.AddThemeConstantOverride("separation", 6);
            plain.AddChild(SkillIcon(online ? member : null));
            plain.AddChild(Grow(Text(Activity(member, online))));
            return plain;
        }

        string label = member.ActionName.Length > 0 ? member.ActionName : member.Skill;
        if (member.Level > 0) label += "  (level " + member.Level + ")";

        Game? game = ModEntry.CurrentGame();
        JoinCheck check = game == null
            ? new JoinCheck(JoinState.Unknown, "Not available right now.")
            : ActionJoiner.Check(game, member.ActionEntity, member.ActionTarget, member.ActionArea);

        string entity = member.ActionEntity;
        string target = member.ActionTarget;
        string area = member.ActionArea;
        bool fight = entity == CombatAccess.EntityId;
        Button join = Action(label, check.State == JoinState.Already ? "TexturedActionButtonGreen8x" : "TexturedButton8x", () => Join(entity, target, area));
        join.Icon = Icons.Skill(LocalId(member.ActionEntity));
        join.ExpandIcon = true;
        join.AddThemeConstantOverride("icon_max_width", 24);
        join.Alignment = HorizontalAlignment.Left;
        join.ClipText = true;
        join.CustomMinimumSize = new Vector2(0, 32);
        join.Disabled = check.State != JoinState.Ready;
        join.TooltipText = check.State switch
        {
            JoinState.Ready => fight
                ? "Click to fight this too. While you both fight it you each get +5% XP and part of the other's damage."
                : "Click to do this too. While you are both on it, you each get +5% XP.",
            JoinState.Already => fight ? "You are fighting this together." : "You are training this together.",
            _ => check.Reason,
        };
        return join;
    }

    private void Join(string entityId, string targetId, string areaId)
    {
        Game? game = ModEntry.CurrentGame();
        if (game == null)
        {
            OnNotice("Not available right now.");
            return;
        }
        JoinCheck result = ActionJoiner.Join(game, entityId, targetId, areaId);
        OnNotice(result.State == JoinState.Ready ? "Joined. Your party bonus starts within a few seconds; theirs within about a minute." : result.Reason);
        Rebuild();
    }

    private void OpenProfile(MemberInfo member)
    {
        _mode = Mode.Profile;
        _profileMember = member;
        _profile = null;
        _profileLoading = true;
        string id = member.Id;
        _service.LoadProfile(id, profile =>
        {
            if (_profileMember?.Id != id) return;
            _profile = profile;
            _profileLoading = false;
            if (IsOpen && _mode == Mode.Profile) RebuildPage();
        });
        RebuildPage();
    }

    private void BuildProfile(GuildInfo guild)
    {
        // Use the freshest copy of this member from the latest sync, if they are still in the guild.
        MemberInfo member = MembersOf(guild).FirstOrDefault(m => m.Id == _profileMember!.Id) ?? _profileMember!;
        bool online = IsOnline(member);

        _page.AddChild(Row(Action("< Back", "TexturedButton8x", () => { _mode = Mode.Guild; RebuildPage(); }),
            Grow(Heading(member.Name + "  -  " + RankLabel(guild.Id, member.Rank, member.Tier) + " of " + guild.Name))));
        if (Looks.PortraitOf(_service, member) is Texture2D portrait)
        {
            Label who = Text(member.Name);
            who.AddThemeFontSizeOverride("font_size", 20);
            Looks.Tint(who, Looks.ColorOf(_service, member));
            _page.AddChild(Row(Looks.Picture(portrait, 96), Grow(who)));
        }

        _page.AddChild(Heading("Right now"));
        _page.AddChild(ActivityControl(member, online));

        if (_profileLoading)
        {
            _page.AddChild(Text("Loading profile..."));
            return;
        }
        if (_profile == null || !_profile.Shared)
        {
            _page.AddChild(Text("This member has not shared a profile yet. They need the latest version of the mod."));
            return;
        }

        Game? game = ModEntry.CurrentGame();

        _page.AddChild(Heading("Skills  (total level " + _profile.Skills.Sum(x => x.Level) + ")"));
        var skills = new GridContainer { Columns = 3 };
        skills.AddThemeConstantOverride("h_separation", 18);
        skills.AddThemeConstantOverride("v_separation", 4);
        foreach (ProfileSkill skill in _profile.Skills)
        {
            string name = LocalId(skill.Id);
            Texture2D? icon = Icons.Skill(name);
            if (game != null && game.Entities.TryGetObjectById(skill.Id, out GameEntity? entity) && entity != null)
            {
                name = entity.DisplayName.Text;
                icon = entity.Icon ?? icon;
            }
            Label label = Text(name);
            label.CustomMinimumSize = new Vector2(120, 0);
            Label level = Text(skill.Level.ToString());
            level.CustomMinimumSize = new Vector2(28, 0);
            level.HorizontalAlignment = HorizontalAlignment.Right;
            skills.AddChild(Row(IconRect(icon, 22), label, level));
        }
        _page.AddChild(skills);

        _page.AddChild(Heading("Equipped gear"));
        if (_profile.Gear.Count == 0) _page.AddChild(Text("Nothing equipped."));
        var gear = new GridContainer { Columns = 2 };
        gear.AddThemeConstantOverride("h_separation", 18);
        gear.AddThemeConstantOverride("v_separation", 4);
        foreach (ProfileGear piece in _profile.Gear)
        {
            gear.AddChild(GearEntry(game, piece));
        }
        _page.AddChild(gear);
    }

    /// <summary>One equipped item: the game's own item icon (with its tooltip) when available, plus the name.</summary>
    private static Control GearEntry(Game? game, ProfileGear piece)
    {
        Control icon = GearIcon(game, piece, out string name);
        Label label = Text(name + (piece.Quantity > 1 ? "  x" + piece.Quantity : "") + "\n" + LocalId(piece.Slot));
        label.CustomMinimumSize = new Vector2(200, 0);
        return Row(icon, label);
    }

    /// <summary>The item picture with a name tooltip, also used by the Players tab on the combat screen.</summary>
    internal static Control GearIcon(Game? game, ProfileGear piece, out string name)
    {
        name = LocalId(piece.Item);
        Texture2D? texture = Icons.Game("res://Assets/Items/" + name + ".png");
        if (game != null && game.Data.TryGetObject<Item>(piece.Item, out Item? item) && item != null)
        {
            name = ((ILocalizedString)item.DisplayName).Text;
            texture = item.Icon;
        }

        // A plain picture, not the game's pooled item icon: that one is built for costs and rewards and shows
        // "owned / needed" counts from the local player's bank, which is wrong for someone else's gear.
        TextureRect icon = IconRect(texture, 32);
        icon.MouseFilter = Control.MouseFilterEnum.Stop;
        icon.TooltipText = name + (piece.Quantity > 1 ? "  x" + piece.Quantity : "") + "\n" + LocalId(piece.Slot);
        return icon;
    }

    private static TextureRect SkillIcon(MemberInfo? member)
    {
        Texture2D? texture = member == null ? null
            : member.HasAction ? Icons.Skill(LocalId(member.ActionEntity)) ?? Icons.Skill(member.Skill)
            : Icons.Skill(member.Skill);
        return IconRect(texture, 24);
    }

    private static TextureRect IconRect(Texture2D? texture, int size) => new()
    {
        Texture = texture,
        CustomMinimumSize = new Vector2(size, size),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
    };

    /// <summary>"MelvorBase:Fishing" to "Fishing".</summary>
    private static string LocalId(string id)
    {
        int colon = id.IndexOf(':');
        return colon >= 0 ? id.Substring(colon + 1) : id;
    }

    // ---- Data helpers ----

    private List<MemberInfo> MembersOf(GuildInfo guild)
    {
        List<MemberInfo> members = _service.Members.GetValueOrDefault(guild.Id) ?? new List<MemberInfo>();
        // Owner, officers, then each custom tier in the order it was made, then plain members.
        IReadOnlyList<GuildTier> tiers = _service.TiersOf(guild.Id);
        int TierOrder(MemberInfo m)
        {
            for (int i = 0; i < tiers.Count; i++) if (tiers[i].Id == m.Tier) return i;
            return tiers.Count;
        }
        return members.OrderBy(m => m.Rank switch { "owner" => 0, "officer" => 1, _ => 2 })
            .ThenBy(m => m.Rank == "member" ? TierOrder(m) : 0)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private bool IsOnline(MemberInfo member) => _service.ServerNow - member.LastSeen < GuildService.OnlineWindowMs;

    private string Activity(MemberInfo member, bool online)
    {
        if (online && member.ActionName.Length > 0) return member.ActionName + " (level " + member.Level + ")";
        if (online) return member.Skill.Length > 0 ? member.Skill + " (level " + member.Level + ")" : "Online";
        if (member.LastSeen <= 0) return "Offline";
        TimeSpan ago = TimeSpan.FromMilliseconds(Math.Max(0, _service.ServerNow - member.LastSeen));
        if (ago.TotalMinutes < 60) return "Last seen " + (int)ago.TotalMinutes + " min ago";
        if (ago.TotalHours < 48) return "Last seen " + (int)ago.TotalHours + " h ago";
        return "Last seen " + (int)ago.TotalDays + " days ago";
    }

    /// <summary>What to call a member: their custom tier's name if they are in one, otherwise their rank.</summary>
    private string RankLabel(string guildId, string rank, string tier) =>
        rank == "member" && _service.Tier(guildId, tier) is GuildTier t ? t.Name : RankName(rank);

    private static string RankName(string rank) => rank switch
    {
        "owner" => "Owner",
        "officer" => "Officer",
        _ => "Member",
    };

    private static List<(string Id, string Name)> SteamFriendList()
    {
        var list = new List<(string, string)>();
        try
        {
            int count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (int i = 0; i < count; i++)
            {
                CSteamID friend = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                list.Add((friend.m_SteamID.ToString(), SteamFriends.GetFriendPersonaName(friend)));
            }
        }
        catch (Exception e)
        {
            ModEntry.Log("Could not read Steam friends: " + e.Message);
        }
        list.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    // ---- Control helpers ----

    // Clicks inside the window are consumed by its panels, so anything arriving here is outside it.
    private void OnBackdropInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Close();
    }

    private static void Clear(Node container)
    {
        foreach (Node child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static ScrollContainer Scroll(Control content)
    {
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(content);
        return scroll;
    }

    // ---- hover text ----

    private PanelContainer? _tip;
    private Control? _tipOwner;

    /// <summary>
    /// Text shown while the mouse is over a control, in a dark box of the mod's own. Used in place of
    /// Godot's tooltip, which the game's theme draws with no background: several lines of it over a busy
    /// page cannot be read.
    /// </summary>
    private void Tip(Control on, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (on.MouseFilter == Control.MouseFilterEnum.Ignore) on.MouseFilter = Control.MouseFilterEnum.Pass;
        on.MouseEntered += () => ShowTip(on, text);
        on.MouseExited += () => HideTip(on);
        on.TreeExiting += () => HideTip(on);
    }

    private void ShowTip(Control on, string text)
    {
        HideTip(_tipOwner);
        bool wide = text.Split('\n').Any(line => line.Length > 64);
        var label = new Label
        {
            Text = text,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            AutowrapMode = wide ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            CustomMinimumSize = new Vector2(wide ? 440 : 0, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", 14);
        label.AddThemeColorOverride("font_color", new Color("E2DBCD"));
        var box = new PanelContainer { TopLevel = true, ZIndex = 100, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.06f, 0.05f, 0.97f),
            BorderColor = new Color(0.55f, 0.47f, 0.3f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 7, ContentMarginBottom = 7,
        });
        box.AddChild(label);
        _backdrop.AddChild(box);
        _tip = box;
        _tipOwner = on;

        // Below and right of the pointer, pulled back inside the window where it would stick out.
        Vector2 size = box.GetCombinedMinimumSize();
        if (wide) size = new Vector2(Math.Max(size.X, 460), size.Y);
        Vector2 screen = _backdrop.GetViewportRect().Size;
        Vector2 at = _backdrop.GetViewport().GetMousePosition() + new Vector2(16, 20);
        if (at.X + size.X > screen.X - 6) at.X = Math.Max(6, screen.X - 6 - size.X);
        if (at.Y + size.Y > screen.Y - 6) at.Y = Math.Max(6, _backdrop.GetViewport().GetMousePosition().Y - size.Y - 10);
        box.GlobalPosition = at;
        box.ResetSize();
    }

    private void HideTip(Control? on)
    {
        if (on == null || !ReferenceEquals(on, _tipOwner)) return;
        _tipOwner = null;
        if (_tip != null && GodotObject.IsInstanceValid(_tip)) _tip.QueueFree();
        _tip = null;
    }

    private static HBoxContainer Row(params Control[] items)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        foreach (Control item in items) row.AddChild(item);
        return row;
    }

    private static Control Grow(Control control)
    {
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return control;
    }

    private static Label Text(string text) => new()
    {
        Text = text,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, // Player-written names must not be translated.
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Label Heading(string text)
    {
        Label label = Text(text);
        label.Modulate = new Color(0.95f, 0.8f, 0.35f);
        return label;
    }

    private static Button TabButton(string text, ButtonGroup group) => new()
    {
        Text = text,
        ToggleMode = true,
        ButtonGroup = group,
        ThemeTypeVariation = "TexturedTabButtonLeft",
        CustomMinimumSize = new Vector2(140, 36),
        MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        FocusMode = Control.FocusModeEnum.None,
    };

    private static Button Action(string text, string variation, Action onPressed)
    {
        var button = new Button
        {
            Text = text,
            ThemeTypeVariation = variation,
            CustomMinimumSize = new Vector2(0, 36),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            FocusMode = Control.FocusModeEnum.None,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        button.Pressed += onPressed;
        return button;
    }

    /// <summary>A button for actions that cannot be undone: the first click arms it, the second runs it.</summary>
    private static Button Confirm(string text, string variation, Action onConfirmed)
    {
        Button button = null!;
        ulong armedAt = 0;
        button = Action(text, variation, () =>
        {
            ulong now = Time.GetTicksMsec();
            if (armedAt != 0 && now - armedAt < 5000)
            {
                onConfirmed();
                return;
            }
            armedAt = now;
            button.Text = "Click again to confirm";
        });
        return button;
    }

    /// <summary>A tick box. `onChanged` gets the new state.</summary>
    private static CheckBox Check(string text, bool on, Action<bool> onChanged)
    {
        var box = new CheckBox
        {
            Text = text,
            ButtonPressed = on,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            FocusMode = Control.FocusModeEnum.None,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        box.Toggled += value => onChanged(value);
        return box;
    }

    /// <summary>Smaller, dimmer text under a setting.</summary>
    private static Label Hint(string text)
    {
        Label label = Text(text);
        label.Modulate = new Color(1, 1, 1, 0.65f);
        label.AddThemeFontSizeOverride("font_size", 13);
        return label;
    }

    private static LineEdit Input(string text, string placeholder, int maxLength, Action<string> onChanged)
    {
        var input = new LineEdit { Text = text, PlaceholderText = placeholder, MaxLength = maxLength };
        input.TextChanged += value => onChanged(value);
        return input;
    }
}
