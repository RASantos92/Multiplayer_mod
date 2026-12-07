Melvor Idle 2 - Guilds and Chat mod (unofficial)
================================================

Adds guilds and a chat window to Melvor Idle 2 for players who have this mod.
Tested on game version 0.11.6-alpha.1 (Windows, Steam).
Full guide: https://github.com/RASantos92/Multiplayer_mod

INSTALL
  1. Close Melvor Idle 2.
  2. Unzip this folder anywhere.
  3. Double-click install.cmd.
  4. Start the game from Steam as usual.

  If the game is not found, run:  install.cmd "D:\path\to\Melvor Idle 2"
  To update the mod, download the new zip and run its install.cmd.

USE (load a save first)
  Guilds
  - Click Guild in the top bar, next to Guide.
  - Click Enable Guilds once. Then Create Guild, or Find Guild and Ask to join.
  - Owners use the Owner tab to invite friends, approve requests and set ranks.
  - Click a member's name to see their skill levels and equipped gear.
  - Click what an online member is doing to do the same action. While you are
    both online on the exact same action, you each get +5% XP in that skill.

  Chat
  - Click the speech-bubble icon in the bottom bar, or press F8.
  - The dropdown at the top picks the channel: Friends, or one of your guilds.
  - Friends chat: one person presses Host, then Invite. If the invite does not
    work, the host presses Copy ID and you type   /join <id>   in the chat box.

UNINSTALL
  Close the game and double-click uninstall.cmd.
  If anything still looks wrong: Steam > right-click the game > Properties >
  Installed Files > Verify integrity of game files.
  To erase your guild data from the server, click "Delete my guild data" in the
  Guild window before uninstalling.

WHAT IT CHANGES
  - Adds a folder data_Melvor2.ModLoader_windows_x86_64 (the mod loader and a copy
    of the .NET runtime files the game already ships).
  - Adds override.cfg next to Melvor2.exe, which tells the game to start the loader.
  - Adds a "mods" folder with Melvor2.Chat.dll.
  - Does not change the game's own files. (Only if Melvor Mod Loader is installed,
    one game DLL is patched instead; the original is kept next to it as .orig.)
  - Your saves are copied to %LOCALAPPDATA%\Melvor2Chat\save-backups first.

PRIVACY
  Friends chat goes through an invite-only Steam lobby.
  Guilds use a small online server run by the mod's author. Nothing is sent to
  it until you click Enable Guilds. After that it receives your Steam ID and
  Steam name, your guilds and rank, your guild chat messages (kept 14 days),
  what you are doing right now, all your skill levels and your equipped gear.
  Guild mates can see these. The +5% party bonus is temporary and never saved,
  but XP earned with it stays on your character.
  The mod never reads or sends your save and does not use the game's cloud account.

This is a fan-made mod, not supported by the game's developers. Use at your own risk.
