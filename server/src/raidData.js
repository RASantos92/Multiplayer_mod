// Guild raid content: Raid Stone recipes, the five raid levels, the guild bonuses a stone can earn and
// the guild raid level curve. It lives on the server so numbers can be retuned without a new mod release.
//
// Stone ids (`skill`) and bonus ids are stored in the database: never reuse or rename one that has been live.
import { createHash } from 'node:crypto';
import { featureOff } from './features.js';
import { RESOURCES } from './raidResources.js';

const mb = (id) => `MelvorBase:${id}`;

// How many of the gem (and as many of the ore) one stone costs. Emerald is the base; a rarer gem needs
// fewer. PROVISIONAL: scaled by the gems' gold values until their geode drop weights have been read from
// a running game.
export const GEM_COST = {
  UncutTopaz: 2250,
  UncutSapphire: 1250,
  UncutRuby: 750,
  UncutEmerald: 500,
  UncutDiamond: 175,
  UncutJadestone: 100,
};

// `interval`: the level 4 bonus can also be a shorter interval (the mod can only shorten some skills).
// `skills`: the game skills the stone's level 4 bonus applies to (default: the skill of the same name).
const stone = (skill, name, gem, ore, extra = {}) => ({ skill, name, gem: mb(gem), ore: mb(ore), qty: GEM_COST[gem], ...extra });
export const STONES = [
  stone('Woodcutting', 'Woodcutting', 'UncutTopaz', 'CopperOre', { interval: true }),
  stone('Mining', 'Mining', 'UncutTopaz', 'IronOre', { interval: true }),
  stone('Firemaking', 'Firemaking', 'UncutTopaz', 'Coal'),
  stone('Fishing', 'Fishing', 'UncutSapphire', 'RuniteOre', { interval: true }),
  stone('Cooking', 'Cooking', 'UncutSapphire', 'CopperOre', { interval: true }),
  stone('Fletching', 'Fletching', 'UncutSapphire', 'MithrilOre', { interval: true }),
  stone('Farming', 'Farming', 'UncutSapphire', 'GoldOre'),
  stone('Smithing', 'Smithing', 'UncutRuby', 'IronOre', { interval: true }),
  stone('Crafting', 'Crafting', 'UncutRuby', 'SilverOre', { interval: true }),
  stone('Ranching', 'Ranching', 'UncutRuby', 'GoldOre'),
  stone('Hunting', 'Hunting', 'UncutRuby', 'AdamantiteOre'),
  stone('Runecrafting', 'Runecrafting', 'UncutEmerald', 'MithrilOre', { interval: true }),
  stone('Herblore', 'Herblore', 'UncutEmerald', 'SilverOre'),
  stone('Beastcrafting', 'Beastcrafting', 'UncutEmerald', 'AdamantiteOre', { interval: true }),
  stone('Agility', 'Agility', 'UncutEmerald', 'RuniteOre'),
  stone('Thieving', 'Thieving', 'UncutDiamond', 'GoldOre', { interval: true }),
  stone('Astrology', 'Astrology', 'UncutDiamond', 'DawnsteelOre'),
  // Combat: XP in every combat skill. Passive: the activities that run beside the main one.
  stone('Combat', 'Combat', 'UncutDiamond', 'DragoniteOre', { skills: ['Attack', 'Strength', 'Defence', 'Ranged', 'Magic', 'Hitpoints', 'Prayer', 'Slayer'] }),
  stone('Passive', 'Passive activities', 'UncutJadestone', 'MeteoriteOre', { skills: ['Farming', 'Ranching'], interval: true, intervalOnly: true }),
];
export const STONE_BY_SKILL = new Map(STONES.map((s) => [s.skill, s]));

/** The level 4 bonus: 5% more XP, or a 5% shorter interval, in the stone's skill. */
export const PLAYER_BONUS = 5;

// The level 5 bonus, which only counts while the stone is in the Guild Tablet. One of these is picked for
// each guild each week. `value` is in percent; interval and requirement bonuses are reductions.
export const GUILD_BONUSES = [
  { id: 'coopDps', name: 'Fight together damage', value: 1 },
  { id: 'coopXp', name: 'Train together XP', value: 1 },
  { id: 'coopInterval', name: 'Train together interval', value: 2 },
  { id: 'groundsNeed', name: 'Guild Grounds requirements', value: 1 },
  { id: 'raidDamage', name: 'Raid damage', value: 1 },
  { id: 'raidReward', name: 'Raid gold', value: 1 },
];
/** However many stones are in the tablet, one kind of bonus never adds up to more than this. */
export const BONUS_CAP = 25;

// The five raid levels.
//   pct      gold, as a percentage of the player's lifetime gold earned
//   floor, ceil  the least and most gold the level ever pays
//   xp       guild raid XP for each rewarded player
//   seconds  how long the boss should last against the party's combined damage
//   mult     how far above the party's average combat level the boss is (level, health and damage)
//   extra    what the level gives on top of gold
export const LEVELS = [
  { level: 1, pct: 0.05, floor: 500, ceil: 250_000, xp: 10, seconds: 90, mult: 1, extra: '' },
  { level: 2, pct: 0.1, floor: 1_000, ceil: 500_000, xp: 20, seconds: 120, mult: 1, extra: '' },
  { level: 3, pct: 0.2, floor: 2_000, ceil: 1_000_000, xp: 40, seconds: 150, mult: 1.05, extra: 'resources' },
  { level: 4, pct: 0.3, floor: 3_000, ceil: 1_500_000, xp: 70, seconds: 180, mult: 1.05, extra: 'player' },
  { level: 5, pct: 0.5, floor: 5_000, ceil: 2_500_000, xp: 120, seconds: 240, mult: 1.1, extra: 'guild' },
];

// ---- guild raid level: 1 to 99, like a skill ----
export const MAX_RAID_LEVEL = 99;
/** XP needed to go from `level` to the next. */
export const xpToNext = (level) => 100 + 25 * (level - 1);
/** `{level, have, need}`: the level total XP gives, the XP into it, and the XP it takes (0 at the top). */
export function raidLevel(xp) {
  let level = 1;
  let have = Math.max(0, Math.floor(xp ?? 0));
  while (level < MAX_RAID_LEVEL && have >= xpToNext(level)) {
    have -= xpToNext(level);
    level++;
  }
  return { level, have, need: level >= MAX_RAID_LEVEL ? 0 : xpToNext(level) };
}
/** Every 5 guild raid levels add 1% to the gold a raid pays. In percent. */
export const levelGoldBonus = (level) => Math.floor(level / 5);

// ---- weeks ----
export const WEEK_MS = 7 * 24 * 60 * 60 * 1000;
/** A guild's week starts with its first raid. `{week, end}`; before that first raid, `{week: 0, end: 0}`. */
export function weekOf(guild, t) {
  const epoch = guild?.raidEpoch ? new Date(guild.raidEpoch).getTime() : 0;
  if (!epoch) return { week: 0, end: 0 };
  const week = Math.max(0, Math.floor((t - epoch) / WEEK_MS));
  return { week, end: epoch + (week + 1) * WEEK_MS };
}
/** The guild bonus level 5 gives this week: the same for everyone in the guild, different week to week. */
export function weeklyBonus(guildId, week) {
  const n = createHash('sha256').update(`${guildId}:${week}`).digest().readUInt32BE(0);
  return GUILD_BONUSES[n % GUILD_BONUSES.length];
}

/** A guild's bonus of one kind from the stones in its tablet, in percent. Nothing while raids are off. */
export const raidBonusOf = (guild, id) => (featureOff(guild, 'raids') ? 0 : Math.min(BONUS_CAP, Math.max(0, guild?.raidBonus?.[id] ?? 0)));

/**
 * The level 3 reward for a stone: `{item, qty}` worth `gold`, from what `skillLevel` has unlocked in the
 * stone's skill (one of the three highest, picked by `roll` in [0, 1)). Null when the skill makes nothing.
 */
export function resourceFor(skill, skillLevel, gold, roll) {
  const open = (RESOURCES[skill] ?? []).filter(([, level]) => level <= skillLevel);
  if (!open.length) return null;
  const top = open.slice(-3);
  const [item, , value] = top[Math.min(top.length - 1, Math.floor(roll * top.length))];
  return { item: mb(item), qty: Math.max(1, Math.floor(gold / value)) };
}
