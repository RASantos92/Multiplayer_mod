// The guild level: one level for the whole guild, 1 to 99, like a skill. It lives on the server so the
// numbers can be retuned without a new mod release.
//
// A guild earns guild XP in two ways:
//   - raids: every player rewarded for a raid earns the guild that raid level's XP (see raidData.js LEVELS);
//   - playing together: a member earns it for time spent on the same action as an online guild mate, the
//     same thing Train together and Fight together reward. Playing alone earns nothing.
//
// The level raises raid gold (levelGoldBonus) and opens the Shared Storage buildings (storageData.js).
// The total is kept in `guilds.raidXp`: the level began as the guild raid level and the field kept its name.

export const MAX_GUILD_LEVEL = 99;
/** Up to this level each level needs 25 XP more than the last; after it, 8% more than the last. */
export const RAMP_FROM = 10;
/** XP needed to go from `level` to the next: 100, 125, ... 325 at level 10, then 350, 380, 410, ... */
export const xpToNext = (level) =>
  level <= RAMP_FROM ? 100 + 25 * (level - 1) : Math.round((xpToNext(RAMP_FROM) * 1.08 ** (level - RAMP_FROM)) / 5) * 5;
/** `{level, have, need}`: the level total XP gives, the XP into it, and the XP it takes (0 at the top). */
export function guildLevel(xp) {
  let level = 1;
  let have = Math.max(0, Math.floor(xp ?? 0));
  while (level < MAX_GUILD_LEVEL && have >= xpToNext(level)) {
    have -= xpToNext(level);
    level++;
  }
  return { level, have, need: level >= MAX_GUILD_LEVEL ? 0 : xpToNext(level) };
}
/** The level of a guild document. */
export const levelOf = (guild) => guildLevel(guild?.raidXp);
/** Every 5 guild levels add 1% to the gold a raid pays. In percent. */
export const levelGoldBonus = (level) => Math.floor(level / 5);

// ---- playing together ----
//   everyMs  a member earns the guild XP for each full stretch of this long spent together
//   xp       guild XP per stretch, for each guild mate on the same action as the member
//   maxMates the most guild mates that count (the same as the mod's party size)
//   gapMs    a guild mate counts as online for this long after their last sync, and a member whose own
//            syncs are further apart than this starts a new stretch
export const TOGETHER = { everyMs: 60_000, xp: 1, maxMates: 4, gapMs: 150_000 };

const COMBAT_ENTITY = 'MelvorBase:Combat';
const actionKey = (status) => (status?.action ? `${status.action.entity}|${status.action.target}` : '');
/** The guild feature that makes this action a shared one: Fight together for combat, Train together otherwise. */
export const togetherFeature = (status) => (status?.action?.entity === COMBAT_ENTITY ? 'partyCombat' : 'partyXp');

/** How many other members on this roster are online and doing exactly what `status` says I am doing, at most `maxMates`. */
export function matesTogether(me, status, roster, t) {
  const mine = actionKey(status);
  if (!mine) return 0;
  const n = roster.filter((m) => m.playerId !== me && actionKey(m.status) === mine && m.lastSeen instanceof Date && t - m.lastSeen.getTime() < TOGETHER.gapMs).length;
  return Math.min(n, TOGETHER.maxMates);
}

/**
 * One sync of a member who is playing together. `mark` is what the member document holds (`{from, at}` in
 * milliseconds: the start of the time not yet paid for, and the last sync that counted), or nothing.
 * `mates` is how many guild mates are with them now. Returns the new mark and the guild XP earned.
 */
export function togetherStep(mark, t, mates) {
  if (!mark || !(t - mark.at <= TOGETHER.gapMs) || t < mark.from) return { mark: { from: t, at: t }, xp: 0 };
  const n = Math.floor((t - mark.from) / TOGETHER.everyMs);
  return { mark: { from: mark.from + n * TOGETHER.everyMs, at: t }, xp: n * TOGETHER.xp * mates };
}
