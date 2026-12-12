using GamesByMalcs.Melvor2;
using Godot;
using Melvor2.Chat.Guilds;

namespace Melvor2.Chat;

/// <summary>
/// The "My look" page of the Guild window: pick one of the game's character portraits and a name colour.
/// Both are saved on the guild server as soon as they are picked, and guild mates see them (see Looks).
/// </summary>
internal sealed partial class GuildWindow
{
    private const float PortraitButton = 72;

    private void BuildLook()
    {
        _page.AddChild(Heading("My look"));
        _page.AddChild(Text("Pick one of the game's characters to represent you, and a colour for your name. Guild mates see "
            + "them in the member list, in your profile, when you fight or train together and in notifications. "
            + "Your name also gets its colour in guild chat."));
        _page.AddChild(Hint("Your choice is saved on the guild server (which portrait and which colour, not the picture) "
            + "and applies in all your guilds. It changes as soon as you pick."));

        string name = _service.Guilds.Count > 0 ? MyNameOr("You") : "You";
        Texture2D? mine = Looks.Portrait(_service.MyPortrait);

        // What guild mates will see.
        Label shown = Text(name);
        shown.AddThemeFontSizeOverride("font_size", 20);
        Looks.Tint(shown, _service.MyColor);
        var preview = new HBoxContainer();
        preview.AddThemeConstantOverride("separation", 10);
        if (mine != null) preview.AddChild(Looks.Picture(mine, 64));
        preview.AddChild(Grow(shown));
        _page.AddChild(preview);

        _page.AddChild(Heading("Name colour"));
        var colours = new HFlowContainer();
        colours.AddThemeConstantOverride("h_separation", 6);
        colours.AddThemeConstantOverride("v_separation", 6);
        for (int i = 0; i < Looks.Palette.Length; i++)
        {
            int index = i;
            (string label, Color colour) = Looks.Palette[i];
            Button pick = Action(label, "TexturedButton8x", () => _service.SetLook(_service.MyPortrait, index));
            pick.ToggleMode = true;
            pick.ButtonPressed = _service.MyColor == index;
            pick.CustomMinimumSize = new Vector2(96, 36);
            if (index > 0) Looks.Tint(pick, index);
            pick.TooltipText = index == 0 ? "The normal text colour." : "Show my name in " + label.ToLowerInvariant() + ".";
            colours.AddChild(pick);
        }
        _page.AddChild(colours);

        _page.AddChild(Heading("Portrait"));
        Game? game = ModEntry.CurrentGame();
        if (game == null)
        {
            _page.AddChild(Text("Load a save to see the portraits."));
            return;
        }
        IReadOnlyList<PortraitChoice> choices = Looks.Choices(game);
        if (choices.Count == 0)
        {
            _page.AddChild(Text("No portraits were found in this version of the game."));
            return;
        }

        var portraits = new HFlowContainer();
        portraits.AddThemeConstantOverride("h_separation", 6);
        portraits.AddThemeConstantOverride("v_separation", 6);
        Button none = Action("None", "TexturedButton8x", () => _service.SetLook("", _service.MyColor));
        none.ToggleMode = true;
        none.ButtonPressed = _service.MyPortrait.Length == 0;
        none.CustomMinimumSize = new Vector2(PortraitButton, PortraitButton);
        none.TooltipText = "Show me without a portrait.";
        portraits.AddChild(none);
        foreach (PortraitChoice choice in choices)
        {
            string id = choice.Id;
            Button pick = Action("", "TexturedButton8x", () => _service.SetLook(id, _service.MyColor));
            pick.Icon = choice.Icon;
            pick.ExpandIcon = true;
            pick.IconAlignment = HorizontalAlignment.Center;
            pick.ToggleMode = true;
            pick.ButtonPressed = _service.MyPortrait == id;
            pick.CustomMinimumSize = new Vector2(PortraitButton, PortraitButton);
            pick.TooltipText = choice.Name;
            portraits.AddChild(pick);
        }
        _page.AddChild(portraits);

        // A portrait picked on a newer game version than this one has no picture here.
        if (_service.MyPortrait.Length > 0 && mine == null)
        {
            _page.AddChild(Hint("The portrait you picked earlier is not in this version of the game. Guild mates who have it still see it."));
        }
    }

    /// <summary>My name as the server knows it, from any roster I am on.</summary>
    private string MyNameOr(string fallback) => _service.MemberById(_service.SteamId)?.Name ?? fallback;

    /// <summary>A member's portrait for the front of a row: the picture, or an empty space of the same size so rows line up.</summary>
    private Control PortraitOf(MemberInfo member, float size) => Looks.Picture(Looks.PortraitOf(_service, member), size);
}
