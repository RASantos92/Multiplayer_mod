using System.Reflection;
using GamesByMalcs.Melvor2.InfoIcons;
using GamesByMalcs.Melvor2.InfoLabels;
using GamesByMalcs.Melvor2.Modifiers;
using GamesByMalcs.Melvor2.Stats.Nodes;
using Godot;
using Melvor2.Chat.GameState;

namespace Melvor2.Chat;

/// <summary>
/// Names the guild's bonuses in the game's own "Modifiers" lists (the tooltip on a skill action, and the
/// same list where the game shows it inline). The game only shows one total per stat there, and the party
/// bonus and Guild Grounds bonuses are already inside those totals, so this adds a short section underneath
/// saying how much of each total comes from the guild.
///
/// Nothing is computed here: each row is asked which modifier entries make up its total, and only entries
/// whose source is one of the mod's own are listed. If the game is not counting a bonus, it is not shown.
///
/// The lists are found from the control under the mouse, so nothing is scanned while the mouse is elsewhere.
/// The section is added as an internal child, which the game's own code (it walks the list's rows and expects
/// every one to be a stat row) never sees.
/// </summary>
internal sealed class ModifierTooltipHook
{
    private const string SectionName = "Melvor2GuildBonuses";
    private const string SignatureMeta = "melvor2_signature";

    private static readonly PropertyInfo? s_stats =
        typeof(ModifierStatLabel).GetProperty("Stats", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private readonly SceneTree _tree;
    private readonly List<ModifierStatView> _views = new();
    private ulong _hoveredId;
    private double _since;
    private bool _logged;

    public ModifierTooltipHook(SceneTree tree)
    {
        _tree = tree;
        if (s_stats == null) ModEntry.Log("Guild bonuses will not show in Modifiers lists: the game's stat rows have changed.");
    }

    /// <summary>Main thread, every frame. Does nothing unless the game is safe to read.</summary>
    public void Tick(double delta)
    {
        if (s_stats == null) return;
        _since += delta;
        if (_since < 0.1) return;
        _since = 0;
        if (ModEntry.CurrentGame() == null) return;

        Control? hovered = _tree.Root.GuiGetHoveredControl();
        ulong id = hovered?.GetInstanceId() ?? 0;
        if (id != _hoveredId)
        {
            _hoveredId = id;
            if (hovered != null) Track(hovered);
        }

        for (int i = _views.Count - 1; i >= 0; i--)
        {
            ModifierStatView view = _views[i];
            if (!GodotObject.IsInstanceValid(view) || !view.IsInsideTree())
            {
                _views.RemoveAt(i);
                continue;
            }
            if (view.IsVisibleInTree()) Refresh(view);
        }
    }

    /// <summary>
    /// Remembers the Modifiers lists that belong to what the mouse is over: the nearest ancestor that has any.
    /// The tooltip is not showing yet when the mouse arrives, so they are remembered whether visible or not.
    /// </summary>
    private void Track(Control hovered)
    {
        int budget = 800;
        Node? node = hovered;
        Node? from = null;
        for (int depth = 0; depth < 7 && node != null && budget > 0; depth++)
        {
            int before = _views.Count;
            bool any = false;
            Search(node, from, ref budget, ref any);
            if (any)
            {
                if (!_logged && _views.Count > before)
                {
                    _logged = true;
                    ModEntry.Log("Modifiers list found " + depth + " level(s) above the hovered control.");
                }
                return;
            }
            from = node;
            node = node.GetParent();
        }
    }

    private void Search(Node node, Node? skip, ref int budget, ref bool any)
    {
        if (budget-- <= 0) return;
        if (node is ModifierStatView view)
        {
            any = true;
            if (!_views.Contains(view)) _views.Add(view);
            return;
        }
        foreach (Node child in node.GetChildren())
        {
            if (child == skip) continue;
            Search(child, null, ref budget, ref any);
            if (budget <= 0) return;
        }
    }

    private void Refresh(ModifierStatView view)
    {
        // Source name, then stat name, to the guild's share of that stat.
        var shares = new List<(string Source, string Stat, double Value, ModifierValueFormat Format)>();
        foreach (Node child in view.GetChildren())
        {
            if (child is not ModifierStatLabel row) continue;
            if (s_stats!.GetValue(row) is not ModifierStatNodes stats) continue;
            foreach (ModifierEntry entry in stats.Sources.Value)
            {
                if (entry.Source is not IGuildBonusSource || entry.Value == 0) continue;
                string source = entry.Source.DisplayName.Message;
                int at = shares.FindIndex(s => s.Source == source && s.Stat == row.StatName);
                if (at < 0) shares.Add((source, row.StatName, entry.Value, row.ValueFormat));
                else shares[at] = (source, row.StatName, shares[at].Value + entry.Value, row.ValueFormat);
            }
        }

        string signature = string.Join("|", shares.Select(s => s.Source + ":" + s.Stat + ":" + Format(s.Value, s.Format)));
        Node? section = null;
        foreach (Node child in view.GetChildren(true))
        {
            if (child.Name == SectionName) section = child;
        }

        if (section != null)
        {
            if (section.HasMeta(SignatureMeta) && section.GetMeta(SignatureMeta).AsString() == signature) return;
            view.RemoveChild(section);
            section.QueueFree();
        }
        if (shares.Count == 0) return;

        var box = new VBoxContainer { Name = SectionName, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 2);
        box.SetMeta(SignatureMeta, signature);
        box.AddChild(new HSeparator { MouseFilter = Control.MouseFilterEnum.Ignore });

        var green = new Color(0.45f, 0.9f, 0.45f);
        foreach (var group in shares.GroupBy(s => s.Source))
        {
            Label head = Line(group.Key);
            head.Modulate = green;
            box.AddChild(head);
            foreach (var share in group)
            {
                // The stat names are the game's own, so they are left to translate like the rows above.
                var name = new Label { Text = "  " + share.Stat, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
                Label value = Line(Format(share.Value, share.Format));
                value.Modulate = green;
                var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                row.AddThemeConstantOverride("separation", 12);
                row.AddChild(name);
                row.AddChild(value);
                box.AddChild(row);
            }
        }
        Label note = Line("Already counted in the totals above.");
        note.Modulate = new Color(0.7f, 0.7f, 0.7f);
        box.AddChild(note);

        view.AddChild(box, false, Node.InternalMode.Back);
    }

    private static Label Line(string text) => new()
    {
        Text = text,
        AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    private static string Format(double value, ModifierValueFormat format) => format switch
    {
        ModifierValueFormat.Percentage => value.ToString("+0.##%;-0.##%"),
        ModifierValueFormat.MsToSeconds => (value / 1000.0).ToString("+0.##s;-0.##s"),
        _ => value.ToString("+0.##;-0.##"),
    };
}
