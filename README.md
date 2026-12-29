# Melvor Idle 2 Guilds and Chat

Chat with your Steam friends and run a guild inside **Melvor Idle 2**.

This is an unofficial, fan-made mod. Windows and Steam only. Tested on game version `0.11.6-alpha.1`.

---

## Install (about 1 minute)

**1. Close Melvor Idle 2.**

**2. Press the Windows key + R.** A small "Run" box opens.

**3. Copy this whole line, paste it into the box, and press Enter:**

```
powershell -NoExit -NoProfile -ExecutionPolicy Bypass -Command "irm https://raw.githubusercontent.com/RASantos92/Multiplayer_mod/main/install.ps1 | iex"
```

**4. A window opens and does the work. Wait for the word `Installed`.** Then close the window and start the game from Steam as usual. If Steam asks how to launch, pick the first option.

The same line also works if you paste it into Command Prompt or PowerShell. If Windows answers step 3 with "Windows cannot access the specified device, path, or file", it is refusing to start PowerShell from the Run box: open the Start menu, type `PowerShell`, open **Windows PowerShell**, and paste the line there.

That's it. To update the mod later, run the same line again. The bottom left of the Guild window shows the version you are running; it turns yellow and says so when a newer one is out.

---

## Guilds

Load your save, then click **Guild** in the top bar (next to Guide).

**First time:** read the short notice, type the **tester code** you were given into the box under it, and click **Enable Guilds**. Nothing is sent anywhere until you do. You only need the code once.

**Join a guild**

- Click **Find Guild**, search, and click **Ask to join**. An owner or officer approves you.
- Or have an owner or officer invite you. The invite shows up in the left column with a **Join** button.

**Start a guild**

1. Click **Create Guild**, type a name, and click **Create**. You are the owner.
2. Open the **Owner** tab to invite Steam friends, approve join requests, promote members to officer, and change the guild's name or description.
3. Friends need the mod installed with guilds enabled before you can invite them.

**Profiles**

Click a member's name in the **Members** tab to see their profile: what they are doing right now, all their skill levels, and their equipped gear. Click **< Back** to return.

**Train together (+5% XP per player)**

In the Members tab, what an online member is doing shows as a button.

1. Click it. If your character meets the game's requirements, it starts the same action.
2. While you and a guild mate are both online on the **exact same action** (same fishing spot, same tree, same ore, same recipe, same enemy), you each get **+5% XP** in that skill. Every extra guild mate on it adds another 5%, up to four others (+20%).
3. A green "Party bonus active" line appears in the Guild window, and the chat tells you when it starts and ends.

- If you can't join, the button is greyed out and hovering it says why, for example "Requires Fishing level 73".
- Joining by button works for Combat, Fishing, Woodcutting, Mining, Thieving, Cooking, Firemaking, Herblore and the smithing-style skills. For anything else, start the same action yourself and the bonus still applies.
- The bonus adds to your other XP bonuses the same way the game's own bonuses do, and it only applies while you are both online. It never applies to offline progress.
- It takes up to about a minute to notice a partner, and ends at once when you stop. After a partner stops or goes offline, it can take a couple of minutes for your bonus to end.

**Fight together**

Click a guild mate's fight in the Members tab to fight the same enemy or dungeon. You each fight your own copy of the enemy, and the mod links the two fights:

- **Their damage helps you.** Each guild mate on your enemy has their own attack bar. When it fills, they attack your enemy, and it hits or misses as often as their own attacks do. You get **15%** of their damage, or **8%** if they are more than 10 combat levels above you. Each hit that lands is rolled between a low and a high amount, like their own hits, and averages out to that share.
- **A Players tab** appears at the end of the tabs above your stats on the Combat page (friends icon; use the arrows if it is off the edge). It shows each player's health, damage per second, attack bar and gear.
- **Each player has a colour.** Their name, their attack bar and the numbers their hits make on the enemy all use it.
- **XP:** you only get combat XP for your own hits, plus the +5% per player bonus on your combat skills. Their hits just make kills, and so loot, faster.
- It only works while you are both online and actually fighting: not while an enemy is spawning, while paused, or during offline progress. Health and damage shown for others can be a few seconds old.

**Who can do what**

| | Member | Officer | Owner |
| --- | --- | --- | --- |
| Guild chat, see who is online, view profiles, train together | Yes | Yes | Yes |
| Invite people, approve join requests | | Yes | Yes |
| Kick | | Members | Anyone |
| Make tiers, put members in them, choose what each tier can use | | Yes | Yes |
| Promote and demote, rename, hand over ownership, disband | | | Yes |

**Tiers**

The owner and officers can make up to 3 tiers of their own for members, for example Recruit, Veteran or Trader, and choose which guild features each tier can use.

1. Open the **Owner** tab (officers: **Manage**) and click **Tiers**. Type a name (2 to 16 letters, numbers, spaces, - and _) and click **Add tier**.
2. Untick what the tier may not use: Guild Grounds, Marketplace, Shared Storage, Train together, Fight together, Guild Raids. A new tier starts with everything ticked.
3. Click **People** on the same tab and, in the **Members** list, pick the tier in the box beside a member's name. **Member** means no tier.

- A member in a tier is shown with the tier's name where it would say Member. They can see their tier and what it leaves out on the Members tab.
- A feature the tier leaves out is off for that member in that guild only: its tab is hidden, they get none of its bonuses and add nothing to it. Their other guilds are not affected.
- Members in no tier, officers and the owner can use everything the guild has switched on. A feature the owner switched off for the whole guild stays off for everyone, whatever a tier says.
- Officers and the owner cannot be put in a tier. Promoting a member to officer takes them out of theirs.
- Deleting a tier makes its members plain members again.
- Losing the Marketplace or Guild Raids through a tier works like switching them off for yourself: listings you made stay up and can still be taken down, anything on its way to you still arrives, and your Raid Stones stay yours and can still be taken out of the Guild Tablet.
- Needs version 0.12.0 or newer to manage tiers. Members on older versions still have the tier's limits applied.

**Good to know**

- You can be in up to 3 guilds. A guild holds up to 50 members.
- Buttons that cannot be undone (Leave, Kick, Disband) need two clicks.
- Guild chat is one of the channels in the chat window (see below). Messages are kept for 14 days.

---

**Guild marketplace**

The **Marketplace** tab in the Guild window lets guild mates sell items to each other for gold.

- **Sell:** click **Sell an item**, pick a category tab and then an item from your bank, and choose how many and the price each. The items leave your bank straight away and wait on the market.
- **Sell from the bank:** select one item in your bank and click **Sell on guild market** under the game's own sell options. It opens the same form with that item chosen; nothing is listed until you confirm.
- **Price limits:** the price must be between 80% and 120% of what the game says the item is worth. The form shows the allowed range and refuses anything outside it.
- **Browse:** the tabs above the listings filter by kind of item (the same kinds the bank uses). Only kinds that are for sale right now get a tab. Hover over an item to see its details and how many you already have in your bank.
- **Min and Max:** next to the price box, **Min** and **Max** set the lowest or highest price allowed.
- **Buy:** click **Buy** on a listing and choose how many. **Buy now** takes your gold and puts the items in your bank within a second or two.
- **Haggle:** in the same panel you can **Make offer** at a lower price (not below 80% of the item's value). The seller sees it under **Offers on your listings** and accepts or declines within 48 hours. If they accept, you pay and get the items automatically.
- **Getting paid:** the gold arrives by itself the next time you are in the game with a save loaded. The chat tells you what sold.
- **Cancel:** click **Cancel** twice on your own listing to get the unsold items back. Listings that do not sell in 14 days come back by themselves.

Good to know:

- Locked items and items with no gold value cannot be listed. Equipped gear is not in your bank, so unequip it first.
- You can have 20 listings per guild.
- Items you buy do not count as "found" for the completion log.
- If your bank is full, bought or returned items wait on the market until there is room.
- Leaving a guild cancels your listings there; the items still come back to you.
- **Delete my guild data** is refused while you have listings or anything waiting to be collected, so nothing gets lost.
- Everyone trading needs version 0.5.0 or newer.

**Shared Storage**

The **Storage** tab in the Guild window holds items and gold for the whole guild, in three buildings. Each opens when the guild reaches a guild level (see **Guild level** below).

| Building | Opens at guild level | Takes |
| --- | --- | --- |
| Granary | 5 | Food |
| Armory | 10 | Weapons, armor and other gear you can equip |
| Treasury | 15 | Rings, amulets and gold |

- **Look inside:** click a building's card. It is highlighted and its contents show underneath. A locked card says which level opens it.
- **Put in:** click **Put items in**, pick an item from your bank and choose how many. Only items that belong in that building are listed. In the Treasury, **Put gold in** does the same for gold.
- **Take out:** click **Take** next to an item (or **Take gold out**) and choose how many. It reaches your bank within a second or two.
- **What you put in belongs to the guild.** Any member allowed to use Shared Storage can take it out, and you cannot undo a deposit except by taking it out again.
- **Who can use it:** every member, unless the owner switched Shared Storage off under **Owner > Features**, or a member's tier has it unticked under **Owner > Tiers**.
- **Recent activity** at the bottom of the tab lists who put in and took out what in the last 30 days.

Good to know:

- Locked bank items and gear you are wearing cannot be put in.
- A building holds up to 200 different items.
- If your bank is full, what you took out waits on the server until there is room.
- Disbanding a guild destroys what is in its storage. Empty it first.
- Needs version 0.13.0 or newer.

**Guild Grounds**

The **Guild Grounds** tab in the Guild window shows places your guild builds up together. Each place has five tasks. When the guild has done all five, every member gets that place's bonus for 30 days.

- **Progress belongs to the guild.** Everything members do and donate goes to the same tasks, and every member gets a finished place's bonus, including someone who joined yesterday.
- **Amounts grow with the guild.** Each task needs its amount once for every member the guild has right now. A new member raises unfinished tasks and a member leaving lowers them.
- **Bonuses last 30 days.** A finished place hides its tasks and shows a bar counting down. In the last 7 days the tasks come back at zero; finishing them again adds 30 days. If the time runs out first, the bonus stops until the tasks are done again.
- **Who contributed:** each task bar is coloured by member. Hover over a colour to see the player and how much they gave. Guild mates can see what you contributed.

- **Tasks you do by playing:** each one names something specific, such as defeating monsters in one combat area, trapping a certain animal, running a named Agility course, pickpocketing a certain target, or making, catching or harvesting certain items. They count by themselves, including what your character did while the game was closed, and they count for every guild you are in. You keep whatever you make.
- **Tasks you donate to:** click **Donate**, pick an item from your bank and choose how many. Any item of the right kind is accepted, and better ones count for more: each step up counts 25% more, each step down 25% less. The panel shows what every item counts as.
- **Donations are final.** The items leave your bank for good and cannot be taken back. You click the Donate button twice to confirm.
- **Bonuses:** small passive bonuses such as +2% protection or 2% faster Fishing. They apply while the game is open and you are in the guild. The same bonus from two guilds does not add up.

Good to know:

- Locked bank items cannot be donated.
- If you give more than a task still needs, only what is needed is taken and the rest comes back.
- Counting starts when you first play with version 0.6.0; earlier kills are not counted.
- If you restore an older save, counting starts again from there.
- Up to version 0.6.1 a guild shared its progress. Since then everyone has their own, starting from what they contributed themselves.
- Needs version 0.6.0 or newer.

**Guild Raids**

The **Raids** tab in the Guild window is where guild members fight one boss together, every week, for rewards. A raid needs at least 2 players and holds up to 5.

*Raid Stones*

- You need a **Raid Stone** to raid. On the **Raid Stones** page, pick a stone on the left and click **Create**. A stone is made from one kind of gem and the same number of one kind of ore, and the pair decides the stone's skill (for example Uncut Sapphire + Runite Ore is the Fishing stone). There is a stone for every skill, one for Combat and one for passive activities. Rarer gems need fewer.
- Creating a stone takes the gems and ore out of your bank for good. You click twice to confirm.
- A guild unlocks raids as soon as any member creates its first stone.
- **Equip** a stone to put it in the Raid Stone slot of the loadout you are wearing. Each loadout has its own slot. A stone is not a game item: it lives on the guild server and the slot is shown on the Raid Stones page, not on the game's equipment screen.
- A stone can earn two bonuses, each once, for good: one for you at raid level 4 and one for the guild at raid level 5. Your bonus only applies while the stone is equipped in the loadout you are wearing.

*The Guild Tablet*

- The round **Guild Tablet** has 50 slots, shared by the guild. Put a stone in with **To tablet**.
- A stone's guild bonus counts for every member, but only while the stone is in the tablet. Bonuses of the same kind add up, to 25% at most.
- A stone in the tablet gives you nothing yourself and cannot be used to raid: it is either equipped or in the tablet. Take it out again at any time. The owner and officers can take anyone's stone out; it goes back to its owner.
- If you leave the guild, your stones come out of its tablet and stay yours.

*Raiding*

- There are five levels. Each rewards you once a week; the guild's week starts with its first raid. After you have cleared a level you can still help others with it, for no reward.
- Click **Open** next to a level to open a waiting area, then **Send Raid Request**: every guild mate who is online gets a small window with a button that takes them there (or to the Raid Stones page if they have no stone equipped). They see it within about a minute. Whoever opened the raid clicks **Start the raid**.
- The boss is a random monster that the weakest fighter in the party can take on: its combat level is never above theirs. If someone weaker joins, the waiting area changes to a boss that fits them too, and the boss it shows is the one you fight. When the raid starts, your character stops what it is doing and fights it in your own game, at full strength. The guild server keeps the boss's real health: everyone's damage comes off the same bar.
- The boss has as much health as the whole party needs about 1.5 to 4 minutes to get through, depending on the level. On levels 3 and 4 it is 5% stronger than the party's average combat level, on level 5 10%.
- The raid is won when the boss falls while at least one fighter is standing. If you die you stay in the raid and watch, and you are still rewarded if the others win. Everyone is told when a fighter falls or leaves, and that fighter's box shows a skull and crossbones.
- **Leaving gives no reward.** Stopping combat, fighting something else, closing the game, pausing or losing the connection for more than about 15 seconds all count as leaving.
- You really fight the boss, so you can die, but the mod switches the game's death penalty off for the raid fight: you should not lose an item. (This is new; if you ever do lose one in a raid, please report it.)

*Rewards*

| Level | Gold (share of the gold your character has earned in its lifetime) | Also |
| --- | --- | --- |
| 1 | 0.05% | |
| 2 | 0.1% | |
| 3 | 0.2% | Resources from your stone's skill worth as much as the gold, only ones you have unlocked. They wait in the **guild chest**, on the Raids tab and at the top of the Marketplace, until you click **Collect**. (The Combat and Passive stones give none.) |
| 4 | 0.3% | A bonus on your stone: 5% XP, or a 5% shorter interval, in its skill. |
| 5 | 0.5% | A guild bonus on your stone, which only counts in the Guild Tablet. One is picked for the guild each week: +1% fight together damage, +1% train together XP, 2% shorter interval while training together, 1% lower Guild Grounds requirements, +1% raid damage or +1% raid gold. |

- Every level has a smallest and a largest amount of gold, whatever you have earned.
- **Guild level:** the guild has one level, 1 to 99, shown with its XP bar on the guild's Members page. Each player rewarded for a raid earns the guild XP (10, 20, 40, 70 and 120 for raid levels 1 to 5). The guild also earns XP while members train or fight together: doing the same action as a guild mate who is online, with Train together (or, in combat, Fight together) switched on. Each member earns 1 XP a minute for each guild mate on the same action (up to 4), so two together earn the guild 2 XP a minute and five together 20. Playing alone earns none. The first levels come quickly (level 5 takes 550 XP in all, level 10 takes 1,800); after level 10 each level takes 8% more XP than the one before. Every 5 levels raise raid gold by 1%, and the Shared Storage buildings open by guild level. Needs version 0.14.0 or newer to see it.
- "Gold earned" is counted by the mod from the game's own statistics: gold from combat, Firemaking and Slayer, from selling and burying items, and from quests. Gold the mod gives you (marketplace sales, raid rewards) is not counted.

Good to know:

- The guild server cannot see anyone's game, so it limits what it accepts: damage is capped by the damage per second you came in with, a boss that falls impossibly fast does not count, and gold earned may only grow so fast. A raid that is "not counted" rewards nobody.
- The shorter-interval bonus exists for the skills whose speed the mod can change: Woodcutting, Mining, Fishing, Cooking, Smithing, Crafting, Fletching, Runecrafting, Beastcrafting, Thieving, Farming and Ranching.
- Everyone raiding needs version 0.10.0 or newer.

**Notifications**

The mod tells you what happens in your guilds, using the game's own notifications.

- **Guild News:** a few seconds after you load your save, a window lists what happened while you were away: items you sold (and the gold you got), offers of yours that were accepted, unsold items that came back, new guild members, and Guild Grounds locations your guild unlocked or renewed. It only appears when there is something to show, and after the game's own "Welcome Back" window.
- **While you play:** the same things show as a small notification in the corner, like the game's "+1 Coal".
- **A guild mate joins you:** when a guild mate starts the same action or fight as you, a large announcement appears, like the one for a level up. To keep it calm there is at most one every 5 minutes, however many people join or leave in that time. Mates who were already there when you started are not announced.
- **A guild mate leaves:** when one of them stops or goes offline, a small notification says who left. This one has no 5-minute limit. Nothing shows when you are the one who stops.
- **Chat messages:** a message in a guild chat, the tester chat or your friends chat shows as a small notification, unless you are looking at that channel.
- **Raids:** a Raid Request shows as a small window with a button to the waiting area. A fighter falling or leaving your raid, the raid starting and its result show as small notifications.
- **Switching them off:** under **My features**, untick **Guild notifications** and/or **Chat message notifications**.
- "New" means new to this PC: the mod remembers the members and locations it last saw in a small file next to your guild key. The first time it sees a guild it shows nothing.
- Needs version 0.9.0 or newer. Nothing extra is sent to the server for this.

**Portraits and name colours**

- In the Guild window, click **My look** (bottom left). Pick one of the game's characters as your portrait and a colour for your name. It changes as soon as you pick, and applies in all your guilds.
- Guild mates see your portrait in the member list, in your profile, on your box when you fight together, and on notifications about you. Your name gets its colour in the member list and in guild chat.
- The list shows every character portrait in the game, including characters you may not have met in the story yet, followed by 16 festive portraits that come with the mod. Guild mates on an older version of the mod see you without a portrait if you pick one of those.
- If you would rather not see other people's portraits and colours, untick **Member portraits and name colours** under **My features**. Others still see yours.

**Tester chat (optional)**

If you want to talk about the mod with other players or report a bug, click **Join tester chat** at the bottom left of the Guild window. A **Testers and bug reports** channel then appears in the chat window (F8), next to your guild channels.

- It is one channel shared by everyone who joined it, whatever guild they are in, or none.
- Everyone in it sees what you write there, with your Steam name. Do not post anything private.
- Nothing is sent to it or read from it until you join. Click **Leave tester chat** to stop; what you already wrote stays for the others.
- Messages are deleted after 14 days, and **Delete my guild data** removes yours straight away.
- Needs version 0.6.1 or newer.

**Switching features off**

Guild Grounds, the Marketplace, Shared Storage, Guild Raids, the bonus XP for training together and the shared damage for fighting together are all optional.

- **For yourself:** click **My features** at the bottom left of the Guild window and untick what you do not want. A feature you switch off is hidden and stops touching your game: with Guild Grounds off you get no bonuses and nothing you do is counted. It is saved on this PC, your guild mates are not affected, and you can switch it back on at any time.
- **For a whole guild (owner only):** open the **Owner** tab and click **Features**. Untick a feature and it is off for every member. Under Guild Grounds you can also switch off single locations.
- **For some members only (owner and officers):** make a tier that leaves the feature out and put those members in it. See **Tiers** above.
- Switching Guild Grounds or a location off pauses it: progress is kept and a finished place's bonus comes back when it is switched on again, but its 30 days keep running.
- Switching the Marketplace off for a guild sends every listed item back to its seller.
- With the Marketplace off for yourself, listings you already made stay up until you switch it back on and take them down. Anything on its way to you still arrives.
- With Guild Raids off, the Raids tab is hidden, nobody gets Raid Requests, and stone and Guild Tablet bonuses stop counting. Stones are kept, can still be taken out of the tablet, and rewards already earned still arrive.

- **Notifications** are under **My features** too, for yourself only: a guild owner cannot switch them for others.

## How to chat

Click the speech-bubble icon in the bottom bar (next to the music icon), or press **F8**.

The dropdown at the top of the chat picks the channel: **Friends**, or one of your guilds.

**Guild chat** just works once you are in a guild: pick the guild's channel and type.

**Friends chat** is a private room for people you invite, guild or not:

1. **One** person clicks **Host**, then **Invite**, and picks friends from the Steam list.
2. Everyone else accepts the Steam invite. You are now in the same chat.
3. Type a message and press Enter.

**If the invite does not show up:**

1. The host clicks **Copy ID** and sends the number to you (Discord, text, anything).
2. You open Chat and type `/join` followed by the number, for example `/join 109775241234567890`.

**Good to know**

- Everyone needs the mod installed.
- Everyone needs the same version of the game.
- Up to 8 people can be in one friends chat.

---

## After a game update

From version 0.7.3 the mod does not change the game's own files, so a game update should leave it in place. (Versions before 0.7.3 were removed by every game update.) If the Guild button and chat icon disappear after an update, close the game and run the install line again. Your guilds are safe: they live on the server, not in the game files.

If the mod stops working after an update, the game probably changed and the mod needs a fix. Let the person who shared this with you know.

---

## Uninstall

Close the game, press the Windows key + R, paste this line, and press Enter:

```
powershell -NoExit -NoProfile -ExecutionPolicy Bypass -Command "irm https://raw.githubusercontent.com/RASantos92/Multiplayer_mod/main/uninstall.ps1 | iex"
```

If anything still looks wrong, Steam can repair the game: right-click **Melvor Idle 2** in your library, choose **Properties**, then **Installed Files**, then **Verify integrity of game files**.

Uninstalling does not remove you from your guilds. To erase your guild data from the server, click **Delete my guild data** in the Guild window before you uninstall.

---

## Problems

| What you see | What to do |
| --- | --- |
| "Melvor Idle 2 is running" | Close the game completely, then run the install line again. |
| "Could not find Melvor Idle 2" | Install the game through Steam first. If it is installed, use the manual install below. |
| No Guild button or chat icon in the game | Load a save first; they only show in game. If still missing, run the install line again. |
| No Guild button, and you also use **Melvor Mod Loader** | Versions before 0.7.1 did not load when that loader was installed. Close the game and run the install line again. The two work side by side from 0.7.1. |
| Friends chat invite does nothing | Use **Copy ID** and `/join` as described above. |
| A member's profile says they have not shared one | They are on an older version. They need to run the install line again. |
| No party bonus | You both need the latest version, both online, on the exact same action. Give it a minute. |
| "Could not reach the guild server" | Check your internet connection and try again in a minute. Friends chat still works without the server. |
| Cannot invite a friend to the guild | They need the mod installed and **Enable Guilds** clicked once. |
| "This Steam account already enabled guilds on another PC" | Your guild key lives on the PC where you first enabled guilds. Ask the person who shared this mod to reset your guild account, then click **Enable Guilds** again. You keep your guilds. |
| "This server is in closed testing" or "That tester code is not right" | Type the tester code from the person who shared this mod into the box above **Enable Guilds**. |
| "Windows cannot access the specified device, path, or file" after pasting the install line into the Run box | Windows refused to start PowerShell from the Run box; nothing was installed. Open the Start menu, type `PowerShell`, open **Windows PowerShell**, and paste the line there. |
| No Guild button after a correct install, or the game log says "An Application Control policy has blocked this file" | Windows **Smart App Control** blocked a version from before 0.7.2, which was not code-signed. Close the game and run the install line again to get a signed version. See "Smart App Control" below. |
| The install window shows "Usage: Melvor2.Patcher" then "Patching failed" | Same cause: Smart App Control blocked the unsigned installer helper of a version before 0.7.2. Run the install line again. |
| The game will not start, or Windows says it blocked something, on a version before 0.7.3 | Windows **Smart App Control** refused the game file those versions changed. Close the game and run the install line again: 0.7.3 puts the original game file back and no longer changes it. See "Smart App Control" below. |
| The game will not start | Run the uninstall line, then verify the game files in Steam. If a file named `Melvor2.ModLoader.log` is in the game folder, send it to the person who shared this mod. |

### Check your install

If the mod still does not show, start the game, load a save, then run this line the same way as the install line. It only reads: it changes nothing and sends nothing anywhere.

```
powershell -NoExit -NoProfile -ExecutionPolicy Bypass -Command "irm https://raw.githubusercontent.com/RASantos92/Multiplayer_mod/main/check.ps1 | iex"
```

It prints how the game is started, which mod files are there, the mod's lines and any errors from the game log, and anything Windows blocked or any crash it recorded. Copy everything between the two `===` lines and send it to the person who shared this mod.

---

## Is this safe?

- **Your saves are backed up first.** Every install copies them to `%LOCALAPPDATA%\Melvor2Chat\save-backups`.
- **Friends chat is invite-only.** It uses a private Steam lobby that only people you invite can join.
- **It does not touch your account.** The mod does not use the game's cloud login and does not read or send your save.
- **Guilds are opt-in.** Nothing goes to the guild server until you click **Enable Guilds**.
- **Guild Grounds change your character.** Donated items are removed from your bank for good, and locations the guild finishes give small real bonuses (combat stats, Fishing and Ranching speed) while the game is open.
- **Shared Storage gives items and gold away.** What you put in belongs to the guild, and the same warning about rolled-back saves as for the marketplace applies.
- **The marketplace moves real items and gold.** A trade cannot be undone by the mod. If a save is rolled back after a trade (an old backup, or the cloud save replacing the local one), items or gold can end up duplicated or lost; the mod cannot detect that. Trade with people you trust.
- **The party bonus is real XP, and shared fights give real loot.** The bonuses themselves are temporary and never written to your save, but the extra XP, kills and loot you earn with them stay on your character like any other.
- **It is easy to undo.** The mod does not change the game's own files; the uninstall line removes what it added.
- **It is unofficial.** The game's developers do not support it, so use it at your own risk.

### Smart App Control

Some Windows 11 PCs have **Smart App Control** turned on (Windows Security > App & browser control). It blocks programs and DLLs that Windows does not recognise, and it blocked older versions of this mod: the Guild button and chat icon never appeared, the installer failed with "Patching failed", or the game did not start at all.

**From version 0.7.2 every release is code-signed**, which Smart App Control accepts, so you do not need to change any Windows setting. If you installed an older version and are blocked, close the game and run the install line again. The signature names the person who publishes this mod, verified by Microsoft; you can see it under Properties > Digital Signatures on the mod's DLL files.

If the mod is still blocked on 0.7.3 or later, run the check line under "Check your install" and send the output to the person who shared this mod. Turning Smart App Control off is your own decision: it lowers your PC's protection and Windows only lets you turn it back on by resetting Windows.

**From version 0.7.3 the game's own files are left untouched.** Earlier versions changed one game file on your PC, which removed its publisher's signature, and Smart App Control could then refuse to start the game. Running the install line again fixes that: it puts the original file back. (If you also use Melvor Mod Loader, the installer still has to change that game file to work alongside it, and Smart App Control will refuse it.)

### What guilds send to the server

Guilds need a small online server so a guild still exists when its members are offline. It is run by the owner of this repository, not by the game's developers.

Once you click **Enable Guilds**, the mod sends:

- your Steam ID and Steam display name
- the guilds you create or join, and your rank in them
- your guild chat messages (deleted after 14 days), and, only if you join the tester chat, the messages you write there, which every player in that chat can read
- what you are doing right now (the skill and the exact action), and when you were last online
- all your skill levels and the gear you have equipped
- the portrait and name colour you pick under **My look**, if you pick any: which of the game's portraits and which colour, not a picture
- while you are fighting: your health, damage per second, combat level, attack speed and chance to hit
- your marketplace listings and offers: the item, quantity and price
- for Shared Storage: the items and gold you put in and take out; guild mates can see who put in and took out what
- for Guild Grounds: for the things its tasks ask for, how many you did since the last report (monsters defeated, animals trapped, Agility courses, Thieving targets, and items made, gathered, burned or buried), and the items you donate; guild mates can see how much you contributed to each task
- for Guild Raids: the Raid Stones you create and where they are; when you enter a raid, your combat level, damage per second, health, the level of your stone's skill and how much gold your character has earned in its lifetime; when you open a raid, the monster your game picked as boss; and during the fight, every couple of seconds, the damage you dealt and your health. The others in the raid see your name, combat level, health and damage, and your guild sees your stones in the Guild Tablet. When the server turns a number down as impossible (too much damage, gold growing too fast), it keeps a record of it for the person running the server. Nobody is banned automatically.

Separately, once guilds are enabled, the mod asks GitHub (where the mod is downloaded from) every few hours for the number of the latest version, to tell you when an update is out. Nothing about you is sent with that request.

It never sends your save, your bank, or anything about your Steam or game account. Other members of your guilds can see your name, portrait and name colour, rank, online status, current action, skill levels, equipped gear and, while you fight, your health and damage.

If you enabled guilds on an earlier version, the Guild window shows the updated notice once and waits for you to accept it before sending the new information.

The server cannot check Steam logins, so your identity is a secret key stored on your PC in `%APPDATA%\Games By Malcs\Melvor Idle 2\mod-data`. Keep that folder if you reinstall Windows.

**Delete my guild data** in the Guild window erases your record, memberships and messages from the server.

<details>
<summary>What exactly does the installer change?</summary>

- Adds a folder `data_Melvor2.ModLoader_windows_x86_64` holding `Melvor2.ModLoader.dll` and a copy of the .NET runtime files the game already ships.
- Adds (or adds two lines to) `override.cfg` next to `Melvor2.exe`, which tells the game engine to start the loader. The loader then starts the untouched game and loads the mods.
- Does not change any of the game's own files. If an older version of the mod patched `GamesByMalcs.Melvor2.dll`, the original is put back.
- Only if Melvor Mod Loader is installed: adds one small startup call to `GamesByMalcs.Melvor2.dll` instead (original kept beside it as `.orig`), because only one loader can start the game.
- Adds a `mods` folder containing `Melvor2.Chat.dll`.

</details>

<details>
<summary>Manual install (download a zip instead)</summary>

1. Download [Melvor2Chat.zip](https://github.com/RASantos92/Multiplayer_mod/releases/latest/download/Melvor2Chat.zip).
2. Right-click the zip and choose **Extract All**.
3. Close the game and double-click `install.cmd` in the extracted folder.
4. Windows may show a blue "Windows protected your PC" box, because `install.cmd` is a plain script file that cannot carry a signature (the programs and DLLs it installs are signed from 0.7.2). Click **More info**, then **Run anyway**.

To remove it, double-click `uninstall.cmd`.

</details>

---

## For developers

Requires the .NET 10 SDK and the game installed through Steam.

| Path | What it is |
| --- | --- |
| `tools/Melvor2.Patcher` | Installer helper: prepares the loader's folder (`link`), or adds the bootstrap call to the game DLL when another loader is installed. |
| `src/Melvor2.ModLoader` | Started by the game engine in place of the game DLL (`DirectStart.cs`); starts the untouched game, then loads every DLL in `<game>\mods` and calls `ModEntry.Init()`. |
| `src/Melvor2.Chat` | The mod: chat window, Steam lobby code, the buttons added to the game's bars, and the guild window (`Guilds/` talks to the server). |
| `src/Melvor2.Chat/GameState` | Reads and drives the game's own model: current action, profile snapshot, joining an action, and the party XP bonus (a modifier added through the game's ModifierSystem). |
| `server/` | The guild API (Node on Vercel, MongoDB Atlas). See `server/README.md`. `server/scripts/fake-partner.mjs` is a throwaway guild member for testing profiles and the party bonus alone. |
| `tools/install.ps1`, `tools/uninstall.ps1` | Build and install from source. |
| `tools/package.ps1` | Builds `dist\Melvor2Chat.zip` for a release. |

**Code signing.** Unsigned builds can be blocked by Windows Smart App Control. `tools/sign.ps1` signs with Azure Artifact Signing (formerly Trusted Signing) when `tools/signing.local.json` exists (copy `tools/signing.example.json`), using your `az login` and the `sign` dotnet tool. `package.ps1` and `install.ps1` call it and say clearly whether the result is signed. No key or password is stored in the repository.

To publish a new version: run `tools\package.ps1`, then create a GitHub release and attach `dist\Melvor2Chat.zip` under exactly that file name. The install line always downloads the latest release.

The mod copies the look of the game's own UI from the live scene tree, because the game's scene files are packed. After a game update moves things, create an empty file `%APPDATA%\Games By Malcs\Melvor Idle 2\mod-probe\ui-probe.request`, load a save, and read `ui-probe.txt` in the same folder (see `src/Melvor2.Chat/UiProbe.cs`). A `game-probe.request` file in the same folder does the same for the game model: action ids, skills, gear and a short modifier test (`GameState/GameProbe.cs`).

Notifications reuse the game's own scenes (`src/Melvor2.Chat/Notifier.cs`); what counts as news is decided in `Guilds/GuildNews.cs`. To see a sample of each kind without waiting for a guild mate, load a save, open chat and type `/testnotify`.

To write another mod: add a class library beside `Melvor2.Chat` with a public static `ModEntry.Init()`. Use built-in Godot nodes and signals; custom `Node` subclasses are not registered with Godot's script system.

The game's own code is not in this repository. `game-ref/` and `decompiled/` are created locally and are gitignored.
