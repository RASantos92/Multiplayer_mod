# Guild API

A small HTTPS API that stores guilds for the Melvor Idle 2 multiplayer mod. It runs as one Vercel function in front of a MongoDB Atlas cluster.

- Node 24, plain ESM JavaScript, the official `mongodb` driver.
- `api/index.js` is the only function; `vercel.json` rewrites every path to it.
- `src/app.js` holds the router, validation and permission rules; `src/store.js` is the only file that talks to MongoDB; `src/http.js` turns a web `Request` into a call to the app.

## Deploy

You need a MongoDB Atlas cluster and its connection string (`mongodb+srv://...`). The connection string goes into Vercel's settings only. Never put it in a file in this repo.

1. Create a free account at <https://vercel.com/signup> (Hobby plan).
2. In a terminal, from this `server/` folder:

   ```powershell
   npx vercel login
   ```

   ```powershell
   npx vercel link
   ```

   Answer the prompts: set up a new project, any name (for example `melvor2-guilds`), code directory `./`. Do not connect it to the Git repository when asked; it is not needed.
3. Add the connection string yourself: open the project on <https://vercel.com>, go to **Settings**, then **Environment Variables**, and add
   - Key `MONGODB_URI`, value: your Atlas connection string with the real password in place of `<db_password>`. Tick **Production** (and Preview if you want preview deploys to work).
   - Optional: key `MONGODB_DB` to change the database name. The default is `melvor2guilds`.
   - Recommended: key `REGISTER_CODE`, a tester code you make up (letters, digits, dashes; upper and lower case are treated the same). While it is set, only people who type it into the mod can enable guilds for the first time. Hand it out privately, not in a public channel. Several codes can be given separated by commas; to retire a code, remove it and deploy again. Players who already enabled guilds are not affected. Without it, anyone can register.
   - Optional: key `MAX_PLAYERS`, a whole number such as `30`. Once that many players have registered (banned ones are not counted), nobody new can register, even with the code. Raise the number and deploy again to let more in.
   - Recommended: key `ADMIN_KEY`, a long random value (40 or more characters, from a password generator). It turns on the admin tool below. Treat it like a password and tick **Sensitive**.
4. In MongoDB Atlas, open **Network Access** (under Security), click **Add IP Address**, choose **Allow access from anywhere** (`0.0.0.0/0`) and confirm. Vercel functions have no fixed IP addresses, so the database password is what protects the cluster. Use a long generated one.
5. Deploy:

   ```powershell
   npx vercel deploy --prod
   ```

   The command prints the production URL, for example `https://melvor2-guilds.vercel.app`.
6. Check it. Open `https://<your-url>/health?db=1` in a browser. It should show `{"ok":true,...,"db":true}`. Then run the end-to-end check, which creates two throwaway players and a guild and deletes them again:

   ```powershell
   node scripts/smoke.mjs https://<your-url>
   ```

7. Put the URL into the mod (see the main README).

Environment variables are read at deploy time, so after changing `MONGODB_URI` run `npx vercel deploy --prod` again.

If `/health?db=1` reports `database_unavailable`: check the password in `MONGODB_URI` (special characters must be URL-encoded), check step 4, and look at the function log under the project's **Logs** tab.

If every path answers with the health JSON, or with 404, the rewrite in `vercel.json` is not passing the path through. This could not be tested before the first deploy; the smoke script will show it straight away.

### Admin tool

With `ADMIN_KEY` set, `scripts/admin.mjs` lets you deal with problems. It asks for the admin key each time, or reads it from the `MELVOR2_ADMIN_KEY` environment variable.

```powershell
node scripts/admin.mjs count
node scripts/admin.mjs find "part of a name"
node scripts/admin.mjs ban 7656119xxxxxxxxxx
node scripts/admin.mjs unban 7656119xxxxxxxxxx
node scripts/admin.mjs delete-guild "Guild name"
node scripts/admin.mjs reset 7656119xxxxxxxxxx
node scripts/admin.mjs refusals [7656119xxxxxxxxxx]
```

- **count** shows how many players have registered, how many were online in the last 5 minutes, day and week, and whether new players can still join (anyone, with the code, or closed because `MAX_PLAYERS` is reached).
- **find** shows matching players with their Steam ID, their guilds and whether they are banned. Use it to get the Steam ID for the other commands. It also accepts a Steam ID.
- **ban** locks that Steam account out of guilds. The player is removed from the guilds they are in, and their chat messages, marketplace listings, offers, requests and invites are removed. Guilds they own are left alone and listed so you can delete the ones that should go. Items they had listed wait for them and come back if you unban them. A ban does not stop the same person using a different Steam account.
- **delete-guild** removes a guild the same way its owner disbanding it would: listed items go back to their sellers. It cannot be undone.
- **reset** is for a player who reinstalled Windows or moved to a new PC and sees "This Steam account already enabled guilds on another PC". It forgets their old key; they click **Enable Guilds** again and keep their guilds and anything waiting on the marketplace. Only do this for someone you are sure owns that Steam account, because whoever enables guilds with that Steam ID next gets the account.

- **refusals** lists what the raid limits turned down, newest first, for everyone or for one Steam ID: the kind (`damage`, `dps`, `too_fast`, `gold_first`, `gold_decreased`, `gold_growth`), the player, what was reported and what was accepted. It is a record to look at, nothing more: the server never bans by itself. Occasional entries are normal (a lost reply makes a game report the same damage twice).

For lower latency, set the function region near the Atlas cluster in the Vercel project under **Settings**, **Functions**.

## Develop

```powershell
npm install
```

```powershell
npm test
```

The tests use `mongodb-memory-server`, which downloads a MongoDB binary on the first run. No Atlas or Vercel account is needed.

## Protocol

Every request and response body is JSON. Bodies are capped at 4 KB, except `PUT /me/profile`, which allows 16 KB.

Every request except `/health` must send `X-Mod-Protocol: 1`. A missing or lower value gets `426`.

Every request except `/health` and `/register` must send `Authorization: Bearer <steamId>:<key>`.

Errors always look like this, with a suitable HTTP status:

```json
{ "error": { "code": "guild_full", "message": "This guild already has 50 members" } }
```

| Status | Codes |
| --- | --- |
| 400 | `invalid_json`, `invalid_steam_id`, `invalid_key`, `invalid_name`, `invalid_guild_name`, `invalid_description`, `invalid_message`, `invalid_status`, `invalid_profile`, `invalid_cursor`, `invalid_rank`, `invalid_target`, `invalid_body`, `invalid_query`, `invalid_feature`, `invalid_tier`, `nothing_to_update` |
| 401 | `unauthorized` (unknown Steam ID or wrong key; register, then retry) |
| 403 | `not_member`, `forbidden`, `feature_off`, `tier_off` |
| 404 | `not_found`, `guild_not_found`, `player_not_found`, `member_not_found`, `request_not_found`, `invite_not_found`, `tier_not_found` |
| 405 | `method_not_allowed` |
| 409 | `steam_id_claimed`, `name_taken`, `already_member`, `guild_limit`, `guild_full`, `too_many_pending`, `owner_cannot_leave`, `owns_guild`, `not_a_join_request`, `tier_limit`, `tier_name_taken`, `conflict` |
| 413 | `body_too_large` |
| 426 | `upgrade_required` |
| 429 | `rate_limited` |
| 500, 503 | `internal`, `database_unavailable` |

Ids: a player id is the SteamID64 as a string. A guild id is a 24-character hex string. Times are milliseconds since the Unix epoch.

### Identity

The server cannot verify Steam logins. On first use the mod generates a random key (32 to 128 characters from `A-Z a-z 0-9 _ - + / =`), stores it locally and registers it. The server keeps only the SHA-256 hash. The first key registered for a Steam ID wins. If the key is lost, the server owner can reset it (see "Admin tool").

Because Steam logins cannot be verified, anyone who can register can also talk to the API with their own program instead of the game, and nothing a client reports about its own bank, damage or levels can be checked. Set `REGISTER_CODE` to limit registration to people you gave the code to.

Requests with a missing or wrong key are counted per IP address; after 30 in a minute that address gets `429` for the rest of the minute.

## Endpoints

### Account

| Method and path | Body | Result |
| --- | --- | --- |
| `GET /health` | | `{ok, service, protocol}`. Add `?db=1` to also ping the database. No headers needed. |
| `POST /register` | `{steamId, name, key, code?}` | `201 {player: {id, name}, created: true}` for a new Steam ID. `200` with `created: false` if the same key is presented again (also updates the name), or when it sets a new key after an admin reset. `409 steam_id_claimed` for a different key. When the server has `REGISTER_CODE` set, a new Steam ID must send a matching `code`: `403 code_required` or `403 code_wrong` otherwise. With `MAX_PLAYERS` set and reached, a new Steam ID gets `403 server_full`. |
| `POST /admin/reset-player` | `{steamId}` | Needs the `X-Admin-Key` header (the server's `ADMIN_KEY`); `404` when no `ADMIN_KEY` is set. Forgets the player's key so their next register sets a new one. |
| `POST /admin/ban`, `POST /admin/unban` | `{steamId}` | Same header. A banned player gets `403 banned` on every call, including `/register` and `/sync`. Banning also removes their memberships (except in guilds they own), messages, listings, offers, requests and invites; the reply lists `ownedGuilds`. |
| `POST /admin/delete-guild` | `{name}` or `{id}` | Same header. Disbands the guild. |
| `POST /admin/stats` | `{}` | Same header. `{players, banned, online, day, week, guilds, maxPlayers, registration}`; `registration` is `open`, `code` or `full`. |
| `POST /admin/find-player` | `{q}` | Same header. `q` is 2 to 32 characters of a name, or a Steam ID. `{players: [{id, name, banned, lastSeen, guilds: [{id, name, rank}]}]}`, up to 20. |
| `GET /me` | | `{player, guilds: [{id, name, description, ownerId, createdAt, rank}], invites: [{guildId, guildName, by, byName, at}], requests: [{guildId, guildName, at}], limits: {maxGuilds, maxMembers}}` |
| `PUT /me/profile` | `{skills: [{id, level}], gear: [{slot, item, qty}]}` | `{ok: true, updatedAt}`. Replaces my whole profile. See Profiles below. |
| `PUT /me/look` | `{portrait, color}` | `{ok: true, look: {portrait, color}}`. The portrait and name colour guild mates see for me. `portrait` is a game id (`Namespace:Name`, at most 80 characters) or empty; `color` is a whole number from 0 to 15, an index into the mod's palette, 0 for none. Both default to none, so `{}` clears the look. `400 invalid_look` otherwise. `GET /me` returns it as `look`, and members in `/sync` and `GET /guilds/:id` carry `portrait` and `color` when set. |
| `GET /players/:id/profile` | | `{player: {id, name}, profile: {skills, gear, updatedAt} or null, status, lastSeen}`. Only for myself or a player I share a guild with; otherwise `403 forbidden`. Unknown player: `404 player_not_found`. |
| `DELETE /me` | | Deletes my player record (including status and profile), memberships, requests, invites I sent and messages. `409 owns_guild` while I own a guild. The Steam ID can be registered again afterwards. |
| `POST /sync` | `{since?, status?, name?}` | See below. |

### `POST /sync`

Meant to be polled every 3 to 60 seconds (the mod uses 3 s with a guild screen open, 8 to 15 s in a party, 10 s while fighting with a guild mate online, 60 s otherwise). It sets my `lastSeen`, optionally my status and name, and returns everything the client needs to refresh.

Request:

- `since`: the `cursor` string from the previous response. Leave it out on the first call to get the latest 100 messages across my guilds.
- `status`: `{skill, level}` to set what I am doing (skill up to 40 characters, level an integer from 0 to 1000000), `null` to clear it, or leave it out to keep it. It may carry an optional `action`, described below.
- `name`: optional, updates my display name.

Response:

```json
{
  "now": 1795400000000,
  "cursor": "1795399999000-6b02...",
  "guilds": [
    { "id": "...", "name": "...", "rank": "member",
      "members": [ { "id": "7656...", "name": "...", "rank": "owner", "joinedAt": 0, "lastSeen": 0, "status": { "skill": "Woodcutting", "level": 42, "at": 0, "action": { "entity": "Melvor:Woodcutting", "target": "Melvor:OakTree", "name": "Oak Tree" } } } ] }
  ],
  "messages": [ { "id": "...", "guildId": "...", "playerId": "7656...", "name": "...", "body": "...", "at": 0 } ],
  "invites": [ { "guildId": "...", "guildName": "...", "by": "7656...", "byName": "...", "at": 0 } ]
}
```

Treat the cursor as opaque and send it back unchanged. Messages arrive oldest first, at most 200 per call; if there are more, the next call continues. The server does not repeat a message for the same cursor chain, but a message you posted yourself is returned both by the `POST` and by the next sync, so drop messages whose `id` you already have. Compare `lastSeen` with `now` to decide who is online. After joining a guild, load its backlog with `GET /guilds/:id/messages`.

#### Current action (mod v0.3)

`status.action` says exactly what the player is doing: `{entity, target, area?, name}`.

- `entity`, `target` and the optional `area` are game ids (see below). Combat uses `area`.
- `name` is the text to display, 1 to 60 characters after control characters are removed.
- A status sent without `action` (or with `action: null`) clears the stored action. `status: null` clears the whole status. Leaving `status` out keeps both.
- A malformed action gets `400 invalid_status` and nothing is stored.
- The action is returned inside `status` wherever a status is returned: sync members, `GET /guilds/:id` members (for fellow members) and `GET /players/:id/profile`. The `action` key is absent when there is none. Unknown fields inside `action` are dropped.

A game id is `<Namespace>:<LocalId>`, where each part starts with an upper-case letter followed by letters and digits (`^[A-Z][A-Za-z0-9]*$`), at most 80 characters in total. Example: `Melvor:OakTree`. The server checks the shape only, not whether the id exists in the game.

### Profiles (mod v0.3)

`PUT /me/profile` stores a snapshot of my skills and equipped gear on my player record.

- `skills`: up to 60 entries of `{id, level}`; `id` is a game id, `level` an integer from 0 to 1000. Each skill id may appear once.
- `gear`: up to 40 entries of `{slot, item, qty}`; `slot` and `item` are game ids, `qty` an integer from 0 to 1000000000. Each slot may appear once; the same item may sit in several slots.
- The upload replaces the whole profile. A list that is left out is stored as empty. Unknown fields are dropped. Anything invalid gets `400 invalid_profile` and the stored profile stays as it was.
- The body may be up to 16 KB. Uploads count against the write rate limit, so send one when something changed, not on every poll.

`GET /players/:id/profile` returns the profile together with the player's name, status and `lastSeen`. `profile` is `null` until the player has uploaded one. Access is checked on every call: the caller must be that player or currently be a member of at least one guild the player is in. A pending join request or invite does not count, and access ends when either side leaves, is kicked, or the guild is disbanded.

### Guilds

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `POST /guilds` | anyone | `{name, description?}` | `201 {guild}`. The caller becomes owner. |
| `GET /guilds/search?q=` | anyone | | `{guilds: [{..., memberCount}]}`, up to 20, name contains `q` (case-insensitive). An empty `q` lists the first 20. `ownerId` is left out. |
| `GET /guilds/:id` | anyone | | `{guild: {..., memberCount, myRank, myPending}, members: [{id, name, rank, joinedAt, lastSeen, status}]}`. Non-members get an empty `members` list and no `ownerId`: who is in a guild is only shown to its members. Officers and the owner also get `requests` and `invites`: `[{playerId, name, by, at}]`. |
| `PATCH /guilds/:id` | owner | `{name?, description?, features?}` | `{guild}`. `features` switches parts of the mod on or off for the guild: see "Feature switches". |
| `DELETE /guilds/:id` | owner | | Disbands: removes the guild, members, requests, invites and messages. |
| `GET /guilds/:id/messages` | members | | `{messages}`: the latest 50, oldest first. |
| `POST /guilds/:id/messages` | members | `{body}` | `201 {message}` |

### Feature switches

A guild's owner can switch parts of the mod off for the whole guild. The list lives in `src/features.js`: `grounds` (Guild Grounds), `market` (Marketplace), `raids` (Guild Raids), `partyXp` (Train together) and `partyCombat` (Fight together). A feature can have parts with their own switch, written `feature:part`; every Guild Grounds location is one, for example `grounds:moat`.

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `GET /features` | anyone | | `{features: [{id, name, text, partsName?, parts?: [{id, name, group}]}]}`: everything that can be switched, for the mod's settings page. |
| `PATCH /guilds/:id` | owner | `{features: {"<key>": true or false}}` | `{guild}`. `true` is on. Only the keys sent change. An unknown key is `400 invalid_feature` and nothing is saved. |

Only what is off is stored, so a guild has everything on until its owner says otherwise, including features added later. A guild is sent with `featuresOff: [keys]` wherever it appears (`/me`, `GET /guilds/:id`, search), and each guild in the `/sync` reply has `off: [keys]`.

- **`market` off:** every listing in the guild ends and its items go back to the seller as a `return` claim with reason `market_closed`; open offers are removed. `GET /guilds/:id/market` answers with empty lists and `off: true`; listing, buying and offering answer `403 feature_off`. Taking a listing down, withdrawing an offer and confirming or failing a claim keep working, so nothing in progress is stranded.
- **`grounds` off, or one location off:** paused. It gives no bonus, takes no counts or donations (a donation is answered with `accepted: 0`, so the game puts the items back) and cannot finish. Progress and a running bonus are kept and count again once it is back on; the days of a bonus keep running meanwhile. Locations that are off are left out of `GET /guilds/:id/grounds`; with `grounds` off the reply has no tiers and `off: true`.
- **`raids` off:** no stones can be made or put into the tablet and no raid can be opened, joined or started (`403 feature_off`); the tablet's bonuses count for nothing, including the one that lowers Guild Grounds amounts; the guild's entry in `/sync` has no `raid`. `GET /guilds/:id/raid` still answers, with `off: true`, and a stone can still be taken out of the tablet. Stones, guild XP and rewards already handed out are kept.
- **`partyXp`, `partyCombat`:** the server only stores these. Each game leaves out the guild mates of a guild that has them off when it works out its own bonus.

A switch that changes moves the guild's `marketRev` or `groundsRev`, so open games reload. Games from before the switches ignore the new fields and see an empty marketplace or fewer locations.

### Custom tiers (mod v0.12)

A guild's owner and officers can make up to 3 tiers for its members and decide which guild features each tier may use. A tier is `{id, name, off: [feature ids]}`: `id` is 8 hex characters, `name` is 2 to 16 letters, digits, spaces, `-` and `_` (not Owner, Officer or Member, and unique in the guild whatever the capitals), and `off` lists the whole features (`grounds`, `market`, `partyXp`, `partyCombat`, `raids`) its members may not use. Only what is off is stored, so a new tier, and a feature added later, starts with everything allowed.

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `POST /guilds/:id/tiers` | owner, officer | `{name, features?}` | `201 {tier, tiers}`. `features` is `{featureId: true or false}`, false meaning the tier may not use it. `409 tier_limit` at 3 tiers, `409 tier_name_taken`, `400 invalid_tier`. |
| `PATCH /guilds/:id/tiers/:tierId` | owner, officer | `{name?, features?}` | `{tier, tiers}`. Only the features named change. `404 tier_not_found`. |
| `DELETE /guilds/:id/tiers/:tierId` | owner, officer | | `{ok, tiers}`. Its members become plain members again. |
| `POST /guilds/:id/members/:playerId/tier` | owner, officer | `{tier}` | `{ok, playerId, tier}`. `tier` is a tier id, or `""` for none. Only a plain member can be put in a tier: the owner and officers get `403 forbidden`, and promoting a member to officer takes them out of theirs. |

A feature runs for a member when the guild has it on and their tier allows it:

- `/me` and each guild in `/sync` carry `tiers: [{id, name, off}]` and `tier` (the id of the caller's own tier, or `""`), and their `featuresOff` / `off` list is the guild's switches **plus what the caller's tier lacks**. A game from before tiers therefore already treats those features as off. `GET /guilds/:id` sends `tiers` and `tier` to members, with `featuresOff` as the guild's own switches only.
- Members in `/sync` and `GET /guilds/:id` carry `tier` when they are in one. Their `rank` stays `member`.
- For a member whose tier lacks it: `market` and `raids` behave as when the guild has them off (`GET` answers with `off: true`, trading and raiding answer `403 tier_off`, and taking down a listing, withdrawing an offer, collecting claims and taking a stone out of the tablet keep working); `grounds` means `GET /guilds/:id/grounds` has `off: true`, donating answers `403 tier_off`, counts sent with `/sync` are not added to that guild, and its entry in `/sync` has no `bonuses`; the guild's entry in `/sync` has no `raid`. `partyXp` and `partyCombat` are applied by the member's own game.

### Guild Grounds (mod v0.7)

Tasks at locations that a guild works through together. A task needs its listed amount once for every member the guild has right now. When every task at a location is done, every member gets its bonus for 30 days: the location is `active`, its progress is cleared and nothing more is counted for it. In the last 7 days it is `renew`: the bonus is still on and the tasks are open again from zero; finishing them adds 30 days to the end date. After the end date it is `open` again and keeps any renewal progress. A member leaving lowers the amounts, which can finish a location. Progress is in `groundsGuild`, what each member gave this round in `groundsGivers`, and the end dates and change counter on the guild document (`groundsDone`, `groundsRev`). (From mod v0.6.2 to v0.6.5 progress belonged to each player; a guild from that time starts with its members' progress added together, once.) The content (locations, tasks, accepted items, bonuses) is in `src/groundsData.js`; change numbers there and deploy. Never rename or reuse a task id that has been live.

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `GET /guilds/:id/grounds` | members | | `{rev, unit, members, tiers: [{id, name, locations: [{id, name, bonus: {id, value, text}, done, state, until, renewFrom, tasks: [{id, kind, text, need, have, mine, top, items?: [{item, worth}], enemies?}]}]}]}`. Amounts are in units of `1/unit` (thousandths). `kind` is `donate` or a label for a counted task (`kill`, `make`, `hunt`, `course`, `thieve`, `burn`, `bury`, `do`); counted tasks also carry `stat` and usually `ids`. `done` is true while the bonus is on, `state` is `open`, `active` or `renew`, and `until` and `renewFrom` are times in milliseconds (0 when `open`). `need` is already multiplied by `members`. `mine` is what the caller gave this round and `top` the largest contributors, `[{id, name, amount}]`. An `active` location's tasks are sent as complete with an empty `top`, which mods before v0.7 show as finished. |
| `POST /guilds/:id/grounds/donate` | members | `{task, item, qty, nonce}` | `{accepted, qty}`. The donor's game has already removed the items; it puts back `qty - accepted`. The same `nonce` always gets the same answer. Progress never passes a task's `need`. A donation to an `active` location is answered with `accepted: 0`. |

Counts ride on `/sync`: the body may carry `grounds: {seq, counts: {counterId: {objectId: n}}}`, how much the game's own per-object counters grew (for example `MelvorBase:CombatEnemyKilled` per monster, `MelvorBase:SmithingItemGained` per item). A task names its counter in `stat` and, usually, the objects that count in `ids`. A batch is applied once per `seq` (numbers must go up), to every guild the player is in, and the reply carries `groundsAck: seq`. Each guild in the `/sync` reply has its `groundsRev` (changes when progress does, and when a location's tasks come back or its bonus ends) and `bonuses: [{id, value}]` for the locations whose bonus is on; the game takes the largest of each bonus over the player's guilds, so nothing counts twice. Nothing is verified: the server cannot see anyone's game.

Leaving, being kicked or a guild disbanding does not touch a player's progress, but the bonuses only apply while they are in at least one guild. Deleting your data removes your progress. Donated items are never returned.

### Guild Raids (mod v0.10)

Guild members fight one boss together for weekly rewards. Every fighter's game fights its own copy of the boss; the server owns the raid: the boss's health, who is in it, who is alive, and the result. A game reports damage, never a win. The content (stone recipes, the five levels, the guild bonuses) is in `src/raidData.js`, the guild level in `src/guildLevel.js`, and the resources level 3 hands out in `src/raidResources.js`; change numbers there and deploy. Never rename or reuse a stone skill or bonus id that has been live. The gem amounts in `GEM_COST` are provisional (scaled by gold value until geode drop weights are known).

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `GET /guilds/:id/raid` | members | | `{rev, off?, unlocked, level, xp, xpNeed, goldBonus, weekEnd, weekly, cleared: [levels], rules: {minParty, maxParty, tabletSlots, maxStones, bonusCap, playerBonus, levels}, recipes: [{skill, name, gem, ore, qty, skills, interval}], bonusList, bonuses: [{id, value}], stones, tablet, fights}`. `stones` are the caller's, `tablet` the guild's; a stone is `{id, skill, ownerId, ownerName, l4: {kind, value} or null, l5: {id, value} or null, tablet: guildId or null}`. `fights` are the raids that are open or being fought, in the shape below. |
| `POST /guilds/:id/raid/stones` | members | `{skill, nonce}` | `201 {stone}`. The game has already removed the gems and ore. The same `nonce` always gives the same stone. The guild's first stone sets `raidUnlocked`. At most 60 stones per player. |
| `DELETE /raid/stones/:stoneId` | owner of the stone | | `{ok}`. Not while it is in a tablet or in a raid. |
| `POST /guilds/:id/raid/tablet` | members | `{stone, on}` | `{ok, bonuses}`. `on: true` puts the caller's stone into this guild's tablet (50 slots, `409 tablet_full`); `on: false` takes it out (also the owner and officers, for anyone's stone). |
| `POST /guilds/:id/raid/fights` | members | `{level, boss: {id, area, name}, stone, combat: {level, dps, maxHp}, gold, skillLevel}` | `201 {fight}`. Opens a waiting area; the caller leads it. `409 raids_locked` before the guild's first stone, `409 already_raiding`, `409 stone_in_tablet`. |
| `POST /guilds/:id/raid/fights/:fightId/join` | members | `{stone, combat, gold, skillLevel}` | `{fight}`. `409 raid_full` (5 players), `409 raid_started`. |
| `POST /guilds/:id/raid/fights/:fightId/invite` | someone in the waiting area | `{players?: [ids]}` | `{ok, invited}`. A Raid Request to the guild mates seen in the last 150 seconds (or only those named); they find it in `/sync`. |
| `POST /guilds/:id/raid/fights/:fightId/start` | the leader | | `{fight}`. Needs 2 players who are still reporting. Sizes the boss and starts the guild's week if it has none. |
| `POST /guilds/:id/raid/fights/:fightId/tick` | a fighter | `{dmg, hp, maxHp}` (may be empty in the waiting area) | `{now, fight}`. The report a game sends about every 2 seconds. Has its own rate limit. |
| `POST /guilds/:id/raid/fights/:fightId/leave` | a fighter | | `{ok}`. Out of the waiting area, or out of the fight for good. |

A fight is `{id, guildId, level, state, leaderId, boss, bossLevel, mult, hp, maxHp, damage, startedAt, endedAt, reason, invited, fighters: [{id, name, level, hp, maxHp, alive, left, dps, damage, helper, skill}], reward?, cleared?}`. `state` is `waiting`, `fighting`, `won`, `lost` (`reason` `wiped` or `timeout`) or `void` (`reason` `too_fast`). `damage` is how much a fighter's damage counts (1 plus the guild's raid damage bonus); the game multiplies what it reports by it. `reward` is the caller's once the raid is won: `{gold, item?, qty?, l4?, l5?}`.

**How a raid is decided**

- **The boss.** At the start each fighter's damage per second is clamped between a floor and a ceiling for their combat level (`RAID_LIMITS.dpsFloor`, `dpsCeil`). The boss gets the sum of those times the level's planned seconds (90 to 240) times its multiplier (1, 1, 1.05, 1.05, 1.1) as health, and the party's average combat level times the multiplier as level. Reporting a lower figure gives a weaker boss but caps the fighter's damage just as low, so the fight takes as long either way.
- **Damage.** A report is accepted up to the fighter's damage per second x the time since their last report x 1.5 (x the raid damage bonus). The rest is dropped and recorded.
- **Winning.** The boss's health reaching 0 with at least one fighter alive and present ends the raid as `won`, unless that took less than half the planned time: then it is `void`, nobody is rewarded, and it is recorded. Everyone dead or gone is `lost`; so is a fight still going after 6 times the planned time.
- **Presence.** A fighter who has not reported for 15 seconds has left, for good, and gets nothing. A fighter reporting 0 health is dead: their later damage counts for nothing, but they stay and are rewarded with the others.
- **Rewards** are worked out here when the raid is won, once per player, level and week (`raidClears`, unique on player, level and week end), and handed out as claims (the same mechanism as the marketplace): kind `raid` for the gold (applied by the game straight away) and kind `chest` for level 3's resources (applied when the player collects them). Gold is the level's share of the fighter's accepted lifetime gold, raised by the guild's raid level (1% per 5 levels) and its raid gold bonus, and always inside the level's floor and ceiling. Whoever already cleared the level this week is a helper: no reward, no raid XP.
- **Lifetime gold** is what the game reports when it enters a raid. It is accepted only as far as it is believable: a first report up to a fixed limit, never lower than before, and growing by at most 2,000,000 or 25% of the last accepted value per day, whichever is more. Rewards use the accepted value as it was when the fighter entered.
- **Stone bonuses and a raid's guild XP** only come from raids accepted here. A stone earns its level 4 bonus once and its level 5 bonus once (`l4`, `l5`, set only while empty). The level 5 bonus is picked per guild and week from the guild id and week number.
- **Refusals.** Everything the limits turn down is written to `raidRefusals` with the player and the numbers (see `admin.mjs refusals`). Nothing is banned automatically.

Raids ride on `/sync` too: each guild in the reply has `raid: {rev, unlocked, level, weekEnd, bonuses: [{id, value}], fights: [{id, level, state, leader, boss, players, mine, invited}]}` (left out while raids are off). `rev` changes when the raid view does. `invited` is the Raid Request. The tablet bonus `groundsNeed` lowers every Guild Grounds amount of that guild; the others (`coopDps`, `coopXp`, `coopInterval`) are applied by each game.

A member leaving or being kicked takes their stones out of that guild's tablet and them out of its raids. Banning a player, or a player deleting their data, also removes their raid records; deleting your data deletes your stones.

### Tester chat (mod v0.6.1)

One chat channel shared by every player who opts in, for talking about the mod and reporting bugs. Its messages are stored like guild messages and reach players through `/sync` with `guildId: "testers"`. They expire after 14 days like all messages, and are removed when their author deletes their data or is banned.

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `POST /testers` | anyone | `{on}` | `{testers}`. `true` joins, `false` leaves. `/me` and `/sync` report the current state as `testers`. |
| `POST /testers/messages` | players who joined | `{body}` | `201 {message}`. Others get `403 not_tester`. Counts against the message rate limit. |

The admin `count` command shows how many players are in the tester chat. To remove someone's messages, `ban` them.

### Joining

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `POST /guilds/:id/join` | anyone | | `201 {joined: false, requested: true}`. If I already hold an invite to this guild, I join at once: `{joined: true}`. |
| `DELETE /guilds/:id/join` | requester | | Cancels my join request. |
| `POST /guilds/:id/invite` | officer, owner | `{steamId}` | `201 {joined: false, invited: true}`. The player must have registered. If they already asked to join, they join at once: `{joined: true}`. |
| `POST /guilds/:id/requests/:playerId` | officer, owner | `{accept}` | `true` accepts a join request. `false` declines a join request or cancels an invite. |
| `POST /invites/:guildId` | the invited player | `{accept}` | Accepts or declines my invite. |

### Members

| Method and path | Who | Body | Result |
| --- | --- | --- | --- |
| `POST /guilds/:id/leave` | officer, member | | The owner gets `409 owner_cannot_leave`: transfer or disband first. |
| `DELETE /guilds/:id/members/:playerId` | officer, owner | | Officers can kick members only. The owner can kick anyone but themself. |
| `POST /guilds/:id/members/:playerId/rank` | owner | `{rank}` | `rank` is `officer` or `member`. |
| `POST /guilds/:id/transfer` | owner | `{playerId}` | The target becomes owner, the old owner becomes officer. |

## Rules enforced on every write

- At most 3 guilds per player and 50 members per guild.
- Guild name: 3 to 24 characters from letters, digits, spaces, `-` and `_`; unique regardless of case.
- Description: up to 200 characters. Message: 1 to 300 characters. Player name: 1 to 32 characters. Control characters are removed from all three; tabs and line breaks become spaces.
- Status action: game ids up to 80 characters, display name 1 to 60 characters. Profile: up to 60 skills (level 0 to 1000) and 40 gear slots (quantity 0 to 1000000000), body up to 16 KB.
- At most 10 pending join requests per player, 20 pending invites per player and 100 pending requests and invites per guild.
- Rate limits, counted in MongoDB: 60 writes per minute and 10 messages per 10 seconds per player, 60 syncs per minute per player, 120 reads per minute per player, 90 raid reports per minute per player, 30 registrations per hour per IP address.
- Messages are deleted automatically after 14 days.

## Data

Database `melvor2guilds` (or `MONGODB_DB`). Indexes are created on the first request after each cold start.

| Collection | Fields | Indexes |
| --- | --- | --- |
| `players` | `_id` (Steam ID), `name`, `keyHash`, `createdAt`, `lastSeen`, `status {skill, level, at, action? {entity, target, area?, name}}`, `profile? {skills [{id, level}], gear [{slot, item, qty}], updatedAt}` | |
| `guilds` | `name`, `nameLower`, `description`, `ownerId`, `createdAt`, `featuresOff?` (switch keys), `tiers?` (`[{id, name, nameLower, off}]`), `marketRev?`, `groundsRev?`, `groundsDone?`, `groundsPooled?` | unique `nameLower`; `ownerId` |
| `members` | `guildId`, `playerId`, `rank`, `tier?` (a custom tier id, plain members only), `joinedAt` | unique `guildId + playerId`; `playerId` |
| `requests` | `guildId`, `playerId`, `kind` (`request` or `invite`), `by`, `at` | unique `guildId + playerId`; `playerId + kind` |
| `messages` | `guildId`, `playerId`, `name`, `body`, `at` | `guildId + at`; `playerId`; `at` expiring after 14 days |
| `ratelimits` | `_id` (bucket, player, window), `n`, `expireAt` | `expireAt` expiring |
| `raidStones` | `ownerId`, `ownerName`, `skill`, `madeIn`, `tablet` (guild id or null), `l4`, `l5`, `nonce`, `createdAt` | see `raidStore.js` |
| `raidFights` | `guildId`, `level`, `state`, `leaderId`, `boss`, `players`, `f` (fighters by player id), `invited`, `maxHp`, `hp`, `bossLevel`, `damage`, `week`, `weekEnd`, `startedAt`, `endedAt`, `reason`, `settled`, `rewards`, `expireAt` | see `raidStore.js`; `expireAt` expiring (a waiting area after 10 minutes unused, a finished raid after 30 days) |
| `raidClears` | `playerId`, `level`, `until` (week end), `fightId`, `at` | unique `playerId + level + until`; expiring |
| `raidRefusals` | `kind`, `playerId`, `at`, and the numbers | see `raidStore.js` |

Raids also keep `raidUnlocked`, `raidXp`, `raidEpoch`, `raidRev` and `raidBonus` on the guild document and `raidGold {v, at}` (the last accepted lifetime gold) on the player.

**Guild level.** One level per guild, 1 to 99 (`src/guildLevel.js`), kept as total XP in `guilds.raidXp` (it began as the guild raid level and the field kept its name). Each guild in `/sync` carries `level`, `xp` (into the level) and `xpNeed` (0 at the top), whether or not raids are on. XP comes from raids (each rewarded player, the raid level's `xp`) and from playing together: on each `/sync`, a member whose status has the same action (`entity` and `target`) as another member of that guild seen in the last 150 seconds earns the guild 1 XP per full minute of it for each such member (at most 4), unless the guild or the member's tier has `partyXp` (or, for `MelvorBase:Combat`, `partyCombat`) off. The time is tracked in `members.together {from, at}`; a gap of more than 150 seconds between the member's own counted syncs starts it again. The server cannot check a reported action, so the rate is what limits it: at most 240 XP an hour per member. A level takes 100 XP, then 25 more each level up to level 10 (325), then 8% more than the level before, rounded to 5: 3,830,475 XP in all for level 99.

`guilds.ownerId` decides who the owner is. No multi-document transactions are used; operations are ordered so that an interrupted one can be repeated.
