using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Entities.OfflineProgress;
using GamesByMalcs.Melvor2.GameMenus;
using GamesByMalcs.Melvor2.Localization;
using GamesByMalcs.Melvor2.Modals;
using GamesByMalcs.Melvor2.Notifications;
using Godot;
using Melvor2.Chat.Guilds;

namespace Melvor2.Chat;

/// <summary>
/// Shows the mod's notifications with the game's own notification parts, so they look and stack like the
/// game's:
///   - <see cref="Toast"/>: the small box in the corner the game uses for "+1 Coal". There is no text-only
///     version of it, so the item one is created empty and its labels are filled in by hand.
///   - <see cref="Announce"/>: the large announcement the game uses for "Level Up!".
///   - <see cref="Summary"/>: the "Welcome Back!" window, with one panel per section, queued behind the
///     game's own windows.
/// Each kind is switched off for the session the first time it fails (a game update moved something), and
/// says so in the log; the chat window still gets its lines.
/// </summary>
internal sealed class Notifier
{
    private const string GoodColour = "#00FF00";
    private const string BadColour = "#FF4500";

    private readonly SceneTree _tree;
    private bool _toastFailed;
    private bool _announceFailed;
    private bool _summaryFailed;

    public Notifier(SceneTree tree) => _tree = tree;

    /// <summary>True while a save is loaded and the game's screen is there to show things on.</summary>
    public bool Ready => GameUi.FindGameView(_tree) != null;

    /// <summary>Text from other players shown where BBCode is read: a "[" must not start a tag.</summary>
    public static string Plain(string text) => text.Replace("[", "[lb]");

    private static string Clip(string text, int max) => text.Length <= max ? text : text.Substring(0, max - 1).TrimEnd() + "…";

    // ---- small corner notification ----

    public void Toast(Texture2D? icon, string title, string detail)
    {
        if (_toastFailed || !Ready) return;
        try
        {
            Main main = GameUi.FindMain(_tree) ?? throw new InvalidOperationException("No Main node.");
            NotificationManager manager = main.Get("Notifications").As<NotificationManager>()
                ?? throw new InvalidOperationException("No notification manager.");
            PackedScene scene = manager.Get("ItemNotificationScene").As<PackedScene>()
                ?? throw new InvalidOperationException("No item notification scene.");

            ItemNotification toast = scene.Instantiate<ItemNotification>();
            try
            {
                // No item is set, so the game neither merges this with an item's notification nor tracks it.
                TextureRect picture = toast.Get("ItemIcon").As<TextureRect>();
                picture.Texture = icon ?? Icons.Chat;
                Label name = toast.Get("ItemName").As<Label>();
                name.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                name.Text = Clip(title, 46);
                name.VisibleCharacters = -1;
                if (toast.Get("QuantityAdded").As<Control>() is Control quantity) quantity.Visible = false;

                // The "in Bank" line is a number label; a plain label with its look takes its place.
                Label bank = toast.InBankQty;
                var line = new Label
                {
                    Text = Clip(detail, 60),
                    AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
                    ThemeTypeVariation = bank.ThemeTypeVariation,
                    LabelSettings = bank.LabelSettings,
                    HorizontalAlignment = bank.HorizontalAlignment,
                    Modulate = bank.Modulate,
                };
                if (bank.HasThemeFontSizeOverride("font_size")) line.AddThemeFontSizeOverride("font_size", bank.GetThemeFontSize("font_size"));
                if (bank.HasThemeColorOverride("font_color")) line.AddThemeColorOverride("font_color", bank.GetThemeColor("font_color"));
                if (bank.HasThemeFontOverride("font")) line.AddThemeFontOverride("font", bank.GetThemeFont("font"));
                bank.Visible = false;
                bank.AddSibling(line);
                // Chat lines take longer to read than "+1 Coal".
                toast.AutoDismissDuration = Math.Max(toast.AutoDismissDuration, 5);
            }
            catch
            {
                toast.Free();
                throw;
            }
            manager.AddNotification(toast);
        }
        catch (Exception e)
        {
            _toastFailed = true;
            ModEntry.Log("Small notifications disabled after error: " + e);
        }
    }

    // ---- large announcement ----

    private sealed class Words(Texture2D? icon, string title, string body) : AnnouncementConfig(icon)
    {
        public override string Title { get; } = title;
        public override string Body { get; } = body;
    }

    /// <summary>`body` is BBCode: pass player-written text through <see cref="Plain"/>.</summary>
    public void Announce(Texture2D? icon, string title, string body)
    {
        if (_announceFailed) return;
        GameView? view = GameUi.FindGameView(_tree);
        if (view == null) return;
        try
        {
            view.Notifications.RequestAnnouncement(new Words(icon, title, body));
        }
        catch (Exception e)
        {
            _announceFailed = true;
            ModEntry.Log("Large notifications disabled after error: " + e);
        }
    }

    // ---- "while you were away" window ----

    /// <summary>One line in the game's offline summary layout: amount, what, and a note on the right.</summary>
    private sealed class Line(NewsItem item) : OfflineSnapshotMessage(new OfflineSnapshotCategory(item.Category, 0), null!)
    {
        public override bool HasGainText => item.Gain.Length > 0;
        public override bool HasCenterText => true;
        public override bool HasRateText => item.Note.Length > 0;

        public override string GetGainText() =>
            "[b][color=" + (item.Good ? GoodColour : BadColour) + "]" + Plain(item.Gain) + "[/color][/b]" + Image(item.GainIcon);

        public override string GetCenterText() => "[right]" + Image(item.Icon) + "[b]" + Plain(item.Row) + "[/b][/right]";

        public override string GetRateText() => item.Note;

        private static string Image(Texture2D? icon) =>
            string.IsNullOrEmpty(icon?.ResourcePath) ? "" : " [img height=1.25em]" + icon!.ResourcePath + "[/img] ";
    }

    private sealed class NewsModal(IReadOnlyList<NewsItem> items, Action<Exception> onFancyFailed) : QueuedModal
    {
        protected override Modal Create()
        {
            OfflineSnapshotModal? fancy = null;
            try
            {
                fancy = ResourceLoader.Load<PackedScene>(OfflineSnapshotModal.ScenePath).Instantiate<OfflineSnapshotModal>();
                Fill(fancy);
                return fancy;
            }
            catch (Exception e)
            {
                // The game's window changed shape: say the same in its plain message window.
                fancy?.Free();
                onFancyFailed(e);
                var plain = new QueuedSimpleModal
                {
                    Title = new LocalizedString("Guild News"),
                    Body = new LocalizedString(string.Join("\n", GuildNews.Sections.SelectMany(section =>
                    {
                        List<NewsItem> rows = items.Where(i => i.Section == section).ToList();
                        return rows.Count == 0 ? Enumerable.Empty<string>()
                            : rows.Select(i => Plain(i.Title) + "  (" + Plain(i.Detail) + ")").Prepend("[b]" + section + "[/b]").Append("");
                    }))),
                    ShowIcon = false,
                    ShowDenyButton = false,
                    ShowCancelButton = false,
                };
                SimpleModal simple = ResourceLoader.Load<PackedScene>(SimpleModal.ScenePath).Instantiate<SimpleModal>();
                simple.Bind(plain);
                return simple;
            }
        }

        /// <summary>Lays the news out the way the game lays out offline progress: a panel per section.</summary>
        private void Fill(OfflineSnapshotModal modal)
        {
            var info = modal.Get("BasicInfoContainer").As<VBoxContainer>();
            var panels = modal.Get("MessageContainer").As<HBoxContainer>();
            var basic = modal.Get("BasicLabelScene").As<PackedScene>();
            var panelScene = modal.Get("EntitySnapshotScene").As<PackedScene>();
            if (info == null || panels == null || basic == null || panelScene == null) throw new InvalidOperationException("The offline summary window has changed.");

            // The window's own heading says "Welcome Back!".
            if (modal.Title.Contains("Welcome")) modal.Title = "Guild News";
            foreach (Node node in modal.FindChildren("*", "", true, false))
            {
                if (node is Label label && label.Text.Contains("Welcome Back"))
                {
                    label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                    label.Text = "Guild News";
                }
                else if (node is RichTextLabel rich && rich.Text.Contains("Welcome Back"))
                {
                    rich.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                    rich.Text = rich.Text.Replace("Welcome Back!", "Guild News").Replace("Welcome Back", "Guild News");
                }
            }
            var away = basic.Instantiate<RichTextLabel>();
            away.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            away.Text = "[center][b]While you were away[/b][/center]";
            info.AddChild(away);

            foreach (string section in GuildNews.Sections)
            {
                List<NewsItem> rows = items.Where(i => i.Section == section).ToList();
                if (rows.Count == 0) continue;

                var panel = panelScene.Instantiate<OfflineSnapshotEntityView>();
                panels.AddChild(panel);
                Label name = panel.Get("EntityName").As<Label>();
                name.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                name.Text = section;
                panel.Get("EntityIcon").As<TextureRect>().Texture = section switch
                {
                    GuildNews.Market => Icons.Game("res://Assets/Icons/Shop.png") ?? Icons.Game("res://Assets/Icons/Bank.png"),
                    GuildNews.Members => Icons.Game("res://Assets/Icons/friends.png"),
                    _ => Icons.Game("res://Assets/Icons/Township.png") ?? Icons.Game("res://Assets/Icons/Quests.png"),
                } ?? Icons.Chat;
                if (panel.Get("PassiveSkillStyleBox").As<StyleBox>() is StyleBox look) panel.AddThemeStyleboxOverride("panel", look);

                var list = panel.Get("MessageContainer").As<VBoxContainer>();
                var headingScene = panel.Get("CategoryLabelScene").As<PackedScene>();
                var rowScene = panel.Get("SnapshotLabelScene").As<PackedScene>();
                foreach (IGrouping<string, NewsItem> group in rows.GroupBy(r => r.Category))
                {
                    var heading = headingScene.Instantiate<OfflineSnapshotCategoryLabel>();
                    heading.SetTitle(group.Key);
                    foreach (Node node in heading.FindChildren("*", "Label", true, false))
                    {
                        if (node is Label label) label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                    }
                    list.AddChild(heading);

                    var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, GrowHorizontal = Control.GrowDirection.Both };
                    box.AddThemeConstantOverride("separation", 2);
                    foreach (NewsItem item in group)
                    {
                        var row = rowScene.Instantiate<OfflineSnapshotLabel>();
                        row.SetOfflineMessage(new Line(item));
                        box.AddChild(row);
                    }
                    list.AddChild(box);
                }
            }
        }
    }

    public void Summary(IReadOnlyList<NewsItem> items)
    {
        if (_summaryFailed || items.Count == 0) return;
        GameView? view = GameUi.FindGameView(_tree);
        if (view == null) return;
        try
        {
            view.Modals.RequestModal(new NewsModal(items, e => ModEntry.Log("Guild news shown as plain text after error: " + e)));
        }
        catch (Exception e)
        {
            _summaryFailed = true;
            ModEntry.Log("Guild news window disabled after error: " + e);
        }
    }
}
