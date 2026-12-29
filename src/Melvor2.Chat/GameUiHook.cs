using GamesByMalcs.Melvor2.CustomControls;
using GamesByMalcs.Melvor2.GameMenus;
using Godot;
using Melvor2.Chat.Guilds;

namespace Melvor2.Chat;

/// <summary>
/// Adds the mod's buttons to the game's own bars while a save is loaded: a chat icon in the footer next to
/// the music icon, and a Guild button in the header next to Guide. The game rebuilds its UI every time a save
/// is loaded, so this re-injects whenever it sees a new game view.
/// </summary>
internal sealed class GameUiHook
{
    private readonly SceneTree _tree;
    private readonly ChatPanel _chat;
    private readonly GuildService _guilds;

    private ulong _viewId;
    private int _frames;
    private Button? _chatButton;
    private Control? _chatBadge;
    private Label? _chatBadgeLabel;
    private GuildWindow? _guild;
    private bool _escDown;
    private CombatTabHook? _combatTab;
    private BankSellHook? _bankSell;

    public bool GuildWindowOpen => _guild is { IsOpen: true };

    private Control? _raidAsk;
    private double _raidAskLeft;

    /// <summary>
    /// A guild mate asks me to join their raid: a small window in the middle of the screen with a button that
    /// goes to the waiting area (or to the Raid Stone screen when I have no stone equipped). It goes away by
    /// itself after a minute and a half. Returns false when there is no game screen to show it on.
    /// </summary>
    public bool ShowRaidRequest(RaidCall call)
    {
        GameView? view = GameUi.FindGameView(_tree);
        if (view == null || _guild == null) return false;
        CloseRaidRequest();

        var panel = new PanelContainer { Name = "Melvor2RaidRequest", ZIndex = 4, MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.1f, 0.09f, 0.07f, 0.96f),
            BorderColor = new Color(0.95f, 0.8f, 0.4f),
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 16, ContentMarginRight = 16, ContentMarginTop = 12, ContentMarginBottom = 12,
        });
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 8);
        var title = new Label { Text = "Raid Request", HorizontalAlignment = HorizontalAlignment.Center, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        title.AddThemeFontSizeOverride("font_size", 20);
        title.Modulate = new Color(0.95f, 0.8f, 0.4f);
        rows.AddChild(title);
        string guild = _guilds.Find(call.GuildId)?.Name ?? "your guild";
        rows.AddChild(new Label
        {
            Text = (call.Leader.Length > 0 ? call.Leader : "A guild mate") + " asks you to join a level " + call.Level + " raid in " + guild
                + (call.Boss.Length > 0 ? "\nBoss (can change to fit who joins): " + call.Boss : ""),
            HorizontalAlignment = HorizontalAlignment.Center,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        });
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 8);
        Button go = RequestButton("Go to the waiting area", "TexturedActionButtonGreen8x");
        go.Pressed += () =>
        {
            CloseRaidRequest();
            _guild?.OpenRaid(call.GuildId, call.FightId);
        };
        Button later = RequestButton("Not now", "TexturedButton8x");
        later.Pressed += CloseRaidRequest;
        buttons.AddChild(go);
        buttons.AddChild(later);
        rows.AddChild(buttons);
        panel.AddChild(rows);

        // In the middle of the screen, laid out the way the guild window is: a layer over the whole game view
        // with a centring container in it. The layer lets clicks beside the request through to the game.
        var layer = new PanelContainer { Name = "Melvor2RaidRequestLayer", ZIndex = 4, MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        layer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(center);
        center.AddChild(panel);
        view.AddChild(layer);
        _raidAsk = layer;
        _raidAskLeft = 90;
        return true;
    }

    private static Button RequestButton(string text, string variation) => new()
    {
        Text = text,
        ThemeTypeVariation = variation,
        CustomMinimumSize = new Vector2(190, 36),
        MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        FocusMode = Control.FocusModeEnum.None,
        AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
    };

    private void CloseRaidRequest()
    {
        if (_raidAsk != null && GodotObject.IsInstanceValid(_raidAsk)) _raidAsk.QueueFree();
        _raidAsk = null;
    }

    public GameUiHook(SceneTree tree, ChatPanel chat, GuildService guilds)
    {
        _tree = tree;
        _chat = chat;
        _guilds = guilds;
        _chat.UnreadChanged += UpdateBadge;
    }

    public void Tick(double delta)
    {
        _guild?.Tick(delta);
        _combatTab?.Frame();
        if (_raidAsk != null && (_raidAskLeft -= delta) <= 0) CloseRaidRequest();

        // Close the guild window on Esc, like the game's own popups.
        bool esc = Input.IsKeyPressed(Key.Escape);
        if (esc && !_escDown && _guild is { IsOpen: true }) _guild.Close();
        _escDown = esc;

        if (_frames++ % 30 != 0) return;

        GameView? view = GameUi.FindGameView(_tree);
        if (view == null)
        {
            _viewId = 0;
            _chatButton = null;
            _chatBadge = null;
            _chatBadgeLabel = null;
            _guild = null;
            return;
        }

        // The combat screen comes and goes with the Combat page, so it is checked every time.
        if (_combatTab != null)
        {
            try
            {
                _combatTab.Tick(view);
            }
            catch (Exception e)
            {
                _combatTab = null;
                ModEntry.Log("Players tab disabled after error: " + e);
            }
        }
        // So does the bank page.
        if (_bankSell != null && view.GetInstanceId() == _viewId)
        {
            try
            {
                _bankSell.Tick(view);
            }
            catch (Exception e)
            {
                _bankSell = null;
                ModEntry.Log("Bank sell button disabled after error: " + e);
            }
        }
        if (view.GetInstanceId() == _viewId) return;

        _viewId = view.GetInstanceId();
        _combatTab = new CombatTabHook(_guilds);
        _bankSell = new BankSellHook(_guilds, itemId => _guild?.OpenSell(itemId));
        Try("chat button", () => AddChatButton(view));
        NativeStyle? style = null;
        Try("native style", () => style = new NativeStyle(view));
        if (style != null)
        {
            Try("chat panel style", () => _chat.ApplyGameStyle(style));
            Try("guild window", () => _guild = new GuildWindow(view, style, _guilds));
            Try("guild button", () => AddGuildButton(view));
        }
        ModEntry.Log("Game UI hooked.");
    }

    private static void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            // One failed piece must not take the others (or the game) down with it.
            ModEntry.Log("Could not add " + what + ": " + e);
        }
    }

    private void AddChatButton(GameView view)
    {
        Control music = view.Footer.Get("MusicButton").As<Control>();
        Node row = music.GetParent();

        Button button;
        try
        {
            button = new AnimatedButton();
        }
        catch (Exception)
        {
            button = new Button();
        }
        button.Name = "Melvor2ChatButton";
        button.ThemeTypeVariation = "TexturedButton8x";
        button.CustomMinimumSize = new Vector2(36, 36);
        button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        button.FocusMode = Control.FocusModeEnum.None;
        button.Icon = Icons.Chat;
        button.IconAlignment = HorizontalAlignment.Center;
        button.ExpandIcon = true;
        button.TooltipText = "Chat (F8)";
        button.Pressed += _chat.Toggle;

        // Borrow the Event Log button's click sound and its little "New!" tag for the unread count.
        Node? eventLog = view.Footer.Get("EventLog").As<Node>();
        if (eventLog != null)
        {
            foreach (Node child in eventLog.GetChildren())
            {
                if (child is AudioStreamPlayer)
                {
                    Node sound = child.Duplicate();
                    sound.Set("Button", button);
                    button.AddChild(sound);
                }
                else if (child is Control tag && _chatBadge == null)
                {
                    _chatBadge = (Control)tag.Duplicate();
                    _chatBadgeLabel = NativeStyle.FindFirst<Label>(_chatBadge);
                    if (_chatBadgeLabel != null) _chatBadgeLabel.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                    foreach (Node n in _chatBadge.GetChildren())
                    {
                        if (n is CanvasItem item) item.Visible = true;
                    }
                    button.AddChild(_chatBadge);
                }
            }
        }

        row.AddChild(button);
        row.MoveChild(button, music.GetIndex() + 1);
        _chatButton = button;
        UpdateBadge();
    }

    private void UpdateBadge()
    {
        if (_chatBadge == null || !GodotObject.IsInstanceValid(_chatBadge)) return;
        _chatBadge.Visible = _chat.Unread > 0;
        if (_chatBadgeLabel != null) _chatBadgeLabel.Text = _chat.Unread > 99 ? "99+" : _chat.Unread.ToString();
    }

    private void AddGuildButton(GameView view)
    {
        Control guide = view.Header.Get("TutorialButton").As<Control>();
        Node row = guide.GetParent();

        var button = (Control)guide.Duplicate();
        button.Name = "Melvor2GuildButton";
        NativeStyle.RebindSound(button, button);

        TextureRect? icon = NativeStyle.FindFirst<TextureRect>(button);
        Texture2D? texture = Icons.Game("res://Assets/Icons/friends.png");
        if (icon != null && texture != null) icon.Texture = texture;

        Label? label = NativeStyle.FindFirst<Label>(button);
        if (label != null)
        {
            label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            label.Text = "Guild";
        }

        if (button is BaseButtonContainer container)
        {
            container.Pressed += () => _guild?.Toggle();
        }
        else
        {
            throw new InvalidOperationException("Guide button is a " + button.GetType().Name + ", not a button container.");
        }

        row.AddChild(button);
        row.MoveChild(button, guide.GetIndex() + 1);
    }
}
