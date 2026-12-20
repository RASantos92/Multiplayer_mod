// Guild raids. Guild members fight one scaled boss together, for weekly rewards.
//
//   stones   a Raid Stone is made in the player's game (which removes the gems and ore from the bank) and
//            recorded here. A player needs one to enter a raid; levels 4 and 5 put a bonus on it. A stone
//            is either carried by its owner or sits in a guild's Guild Tablet, where its level 5 bonus
//            counts for the whole guild.
//   raid     a waiting area (`waiting`), then the fight (`fighting`), then `won`, `lost` or `void`.
//   fight    every fighter's game fights its own copy of the boss and reports the damage it dealt and its
//            health every couple of seconds (`tick`). The boss's health, who is in the fight, who is alive
//            and the result are decided here. A game never reports "we won".
//   rewards  worked out and recorded here when the boss falls, once per player, level and week, and handed
//            out as claims the player's game applies and confirms (see market.js).
//
// The server cannot see anyone's game, so nothing a game reports can be proven. It is only bounded:
// damage is capped by the damage per second the fighter came in with, a boss cannot fall faster than its
// health allows, a fighter has to report steadily to be rewarded, lifetime gold can only grow slowly, and
// every level's gold has a floor and a ceiling. What the limits turn down is recorded (`raidRefusals`).
import { ObjectId } from 'mongodb';
import { HttpError } from './app.js';
import { featureOff, featureOffError } from './features.js';
import { tierBlocks, tierOffError } from './tiers.js';
import {
  BONUS_CAP, GUILD_BONUSES, LEVELS, PLAYER_BONUS, STONES, STONE_BY_SKILL, raidBonusOf, resourceFor, weekOf, weeklyBonus,
} from './raidData.js';
import { TOGETHER, levelGoldBonus, levelOf } from './guildLevel.js';

export const RAID_LIMITS = {
  minParty: 2,
  maxParty: 5,
  tabletSlots: 50,
  maxStones: 60, // per player, carried and in tablets together
  onlineMs: 150_000, // a guild mate seen this recently can be sent a Raid Request
  lobbyMs: 10 * 60_000, // a waiting area nobody has looked at for this long closes
  keepMs: 30 * 24 * 60 * 60_000, // how long a finished raid is kept as a record
  gapMs: 15_000, // a fighter who has not reported for this long has left
  slack: 1.5, // damage accepted, as a multiple of the fighter's damage per second
  minShare: 0.5, // a boss that falls in less than this share of its planned time does not count
  maxFactor: 6, // a fight still going after this many times its planned time is lost
  // Damage per second by combat level: what a fighter is taken to have at least, and at most.
  dpsFloor: (level) => Math.max(1, Math.round(level * 0.5)),
  dpsCeil: (level) => 100 + 30 * level,
  // Lifetime gold earned: the most a first report is taken as, and how fast it may grow afterwards
  // (per day: this much, or this share of the last accepted value, whichever is more).
  goldFirst: 2_000_000_000,
  goldPerDay: 2_000_000,
  goldSharePerDay: 0.25,
  maxGold: 1e15,
  maxHp: 1e9,
  maxDamage: 1e12,
};

const DAY_MS = 24 * 60 * 60 * 1000;
const GAME_ID_RE = /^[A-Z][A-Za-z0-9]*:[A-Z][A-Za-z0-9_]*$/;
const NONCE_RE = /^[A-Za-z0-9_-]{8,64}$/;
const bad = (code, message) => new HttpError(400, code, message);
const conflict = (code, message) => new HttpError(409, code, message);
const notFound = (code, message) => new HttpError(404, code, message);
const isInt = (v, min, max) => Number.isSafeInteger(v) && v >= min && v <= max;
const ms = (d) => (d ? new Date(d).getTime() : 0);
const LEVEL = new Map(LEVELS.map((l) => [l.level, l]));

function vId(v, code, what) {
  if (typeof v !== 'string' || !/^[0-9a-f]{24}$/.test(v)) throw notFound(code, `${what} not found`);
  return new ObjectId(v);
}

const stoneOut = (s) => ({
  id: String(s._id),
  skill: s.skill,
  ownerId: s.ownerId,
  ownerName: s.ownerName,
  l4: s.l4 ?? null,
  l5: s.l5 ?? null,
  tablet: s.tablet ? String(s.tablet) : null,
  createdAt: ms(s.createdAt),
});

/** Gold for clearing `level`: a share of lifetime gold, raised by the guild's bonuses, inside the level's limits. */
export function goldFor(level, lifetime, bonusPercent) {
  const L = LEVEL.get(level);
  const gold = Math.floor((lifetime * L.pct) / 100 * (1 + bonusPercent / 100));
  return Math.max(L.floor, Math.min(L.ceil, gold));
}

export function createRaid({ store, now, guildCtx, requireRank, limits = {}, random = Math.random }) {
  const R = { ...RAID_LIMITS, ...limits };
  const date = (t = now()) => new Date(t);

  const refuse = (kind, playerId, extra) => store.insertRefusal({ kind, playerId, at: date(), ...extra });

  /** My guild, for anything that raids. Looking, and taking a stone back, still work while raids are off. */
  async function memberCtx(idParam, me, { evenIfOff = false } = {}) {
    const ctx = await guildCtx(idParam, me);
    requireRank(ctx, 'owner', 'officer', 'member');
    if (!evenIfOff && featureOff(ctx.guild, 'raids')) throw featureOffError('raids');
    if (!evenIfOff && tierBlocks(ctx.tier, 'raids')) throw tierOffError('raids');
    return ctx;
  }

  /** The guild's bonuses from the stones in its tablet, added up and capped: `{bonusId: percent}`. */
  async function recountBonus(guildId) {
    const sum = {};
    for (const s of await store.tabletOf(guildId)) {
      if (s.l5?.id) sum[s.l5.id] = Math.min(BONUS_CAP, (sum[s.l5.id] ?? 0) + (s.l5.value ?? 0));
    }
    await store.setRaidBonus(guildId, sum);
    // The Guild Grounds amounts depend on one of them.
    await store.bumpGrounds(guildId);
  }
  const bonusesOf = (guild) => GUILD_BONUSES.map((b) => ({ id: b.id, value: raidBonusOf(guild, b.id) })).filter((b) => b.value > 0);

  /**
   * The lifetime gold earned a player reports, as far as it is believable: it never goes down and only
   * grows so fast. Returns the value rewards are worked out from.
   */
  async function acceptGold(player, reported, t) {
    const prev = player.raidGold;
    let v;
    if (!prev) {
      v = Math.min(reported, R.goldFirst);
      if (reported > R.goldFirst) await refuse('gold_first', player._id, { reported, accepted: v });
    } else if (reported < prev.v) {
      v = prev.v;
      await refuse('gold_decreased', player._id, { reported, accepted: v });
    } else {
      const room = Math.floor(Math.max(R.goldPerDay, prev.v * R.goldSharePerDay) * Math.max(0, t - ms(prev.at)) / DAY_MS);
      v = Math.min(reported, prev.v + room);
      if (reported > v) await refuse('gold_growth', player._id, { reported, accepted: v, was: prev.v });
    }
    if (!prev || v !== prev.v) await store.setRaidGold(player._id, v, date(t));
    return v;
  }

  // ---- what a game sends when it enters a raid ----
  function vEntry(body) {
    const c = body.combat;
    if (c === null || typeof c !== 'object' || Array.isArray(c)) throw bad('invalid_raid', 'combat must be an object');
    if (!isInt(c.level, 1, 100000)) throw bad('invalid_raid', 'combat.level must be a whole number, at least 1');
    if (!isInt(c.dps, 0, 1e9)) throw bad('invalid_raid', 'combat.dps must be a whole number, 0 or more');
    if (!isInt(c.maxHp, 1, R.maxHp)) throw bad('invalid_raid', 'combat.maxHp must be a whole number, at least 1');
    if (!isInt(body.gold ?? 0, 0, R.maxGold)) throw bad('invalid_raid', 'gold must be a whole number, 0 or more');
    if (!isInt(body.skillLevel ?? 1, 1, 1000)) throw bad('invalid_raid', 'skillLevel must be a whole number from 1 to 1000');
    return { level: c.level, dps: c.dps, maxHp: c.maxHp, gold: body.gold ?? 0, skillLevel: body.skillLevel ?? 1 };
  }

  /** The stone a player enters with: theirs, and carried (not in a tablet). */
  async function entryStone(me, stoneParam) {
    const stone = await store.getStone(vId(stoneParam, 'stone_not_found', 'Raid Stone'));
    if (!stone || stone.ownerId !== me) throw notFound('stone_not_found', 'Raid Stone not found');
    if (stone.tablet) throw conflict('stone_in_tablet', 'That Raid Stone is in a Guild Tablet. Equip another one, or take it out first.');
    return stone;
  }

  async function fighterDoc(player, body, t) {
    const entry = vEntry(body);
    const stone = await entryStone(player._id, body.stone);
    if (await store.liveFightOfPlayer(player._id)) throw conflict('already_raiding', 'You are already in a raid');
    const lifetime = await acceptGold(player, entry.gold, t);
    // The damage per second the boss is sized for and the fighter's damage is capped by.
    const cap = Math.max(R.dpsFloor(entry.level), Math.min(entry.dps, R.dpsCeil(entry.level)));
    if (entry.dps > cap) await refuse('dps', player._id, { reported: entry.dps, accepted: cap, level: entry.level });
    return {
      name: player.name, level: entry.level, cap, hp: entry.maxHp, maxHp: entry.maxHp, alive: true, left: false, dmg: 0,
      stone: stone._id, skill: stone.skill, skillLevel: entry.skillLevel, lifetime, joinedAt: t, lastAt: t,
    };
  }

  const fightersOf = (fight) => Object.entries(fight.f ?? {}).map(([id, f]) => ({ id, ...f }));

  /**
   * The boss for a party: health for about the level's planned time against everyone's damage together,
   * and a combat level that follows the party's average.
   */
  function sizeBoss(L, party) {
    if (!party.length) return { maxHp: 0, bossLevel: 0 };
    return {
      maxHp: Math.max(1, Math.min(R.maxDamage, Math.round(party.reduce((sum, f) => sum + f.cap, 0) * L.seconds * L.mult))),
      bossLevel: Math.max(1, Math.round((party.reduce((sum, f) => sum + f.level, 0) / party.length) * L.mult)),
    };
  }

  function fightOut(fight, me, cleared) {
    const L = LEVEL.get(fight.level);
    const fighters = fightersOf(fight);
    const mine = fight.f?.[me];
    // In the waiting area: the boss as it would be if the raid started with everyone who is here now.
    const size = fight.state === 'waiting' ? sizeBoss(L, fighters.filter((f) => !f.left)) : { maxHp: fight.maxHp ?? 0, bossLevel: fight.bossLevel ?? 0 };
    return {
      id: String(fight._id),
      guildId: String(fight.guildId),
      level: fight.level,
      state: fight.state,
      leaderId: fight.leaderId,
      boss: fight.boss,
      bossLevel: size.bossLevel,
      mult: L.mult,
      hp: fight.state === 'waiting' ? size.maxHp : Math.max(0, fight.hp ?? 0),
      maxHp: size.maxHp,
      // How much of a fighter's damage counts: the guild's raid damage bonus is already in it.
      damage: fight.damage ?? 1,
      startedAt: ms(fight.startedAt),
      endedAt: ms(fight.endedAt),
      reason: fight.reason ?? '',
      invited: (fight.invited ?? []).includes(me),
      fighters: fighters.map((f) => ({
        id: f.id, name: f.name, level: f.level, hp: f.hp, maxHp: f.maxHp, alive: f.alive, left: f.left, dps: f.cap, damage: f.dmg,
        // Someone who has cleared this level already is helping: no reward for them.
        helper: f.helper === true,
        skill: f.skill,
      })),
      ...(mine && fight.state === 'won' ? { reward: fight.rewards?.[me] ?? null } : {}),
      ...(cleared ? { cleared: cleared.includes(fight.level) } : {}),
    };
  }

  /** A fighter is in the fight for the result only while they keep reporting. */
  const present = (f, t) => !f.left && t - f.lastAt <= R.gapMs;

  /**
   * Ends a fight that is over: the boss is down, nobody is left standing, or it has gone on too long.
   * Returns the fight as it is afterwards.
   */
  async function conclude(fight, t) {
    if (fight.state !== 'fighting') return fight;
    const fighters = fightersOf(fight);
    // Fighters whose reports stopped have left, for good.
    const gone = fighters.filter((f) => !f.left && t - f.lastAt > R.gapMs);
    if (gone.length) {
      const set = {};
      for (const f of gone) {
        set[`f.${f.id}.left`] = true;
        set[`f.${f.id}.leftAt`] = t;
      }
      fight = (await store.fightUpdate({ _id: fight._id, state: 'fighting' }, { $set: set })) ?? (await store.getFight(fight._id)) ?? fight;
      if (fight.state !== 'fighting') return fight;
    }
    const standing = fightersOf(fight).filter((f) => f.alive && !f.left);
    const L = LEVEL.get(fight.level);
    let state = null;
    let reason = '';
    if (fight.hp <= 0 && standing.length) {
      // The caps make a faster win impossible for honest games, so one that is faster is not counted.
      if (t - ms(fight.startedAt) < L.seconds * 1000 * R.minShare) {
        state = 'void';
        reason = 'too_fast';
        await refuse('too_fast', fight.leaderId, { fightId: fight._id, guildId: fight.guildId, level: fight.level, tookMs: t - ms(fight.startedAt), maxHp: fight.maxHp });
      } else state = 'won';
    } else if (!standing.length) {
      state = 'lost';
      reason = 'wiped';
    } else if (t - ms(fight.startedAt) > L.seconds * 1000 * R.maxFactor) {
      state = 'lost';
      reason = 'timeout';
    }
    if (!state) return fight;
    const ended = await store.fightUpdate(
      { _id: fight._id, state: 'fighting' },
      { $set: { state, reason, endedAt: date(t), expireAt: date(t + R.keepMs) } },
    );
    if (ended) await store.bumpRaid(fight.guildId);
    return ended ?? (await store.getFight(fight._id)) ?? fight;
  }

  /**
   * Hands out what a won raid gives. Every step is keyed on the fight and the player, so running it again
   * after a failure part-way gives nothing twice.
   */
  async function settle(fight, t) {
    if (fight.state !== 'won' || fight.settled) return fight;
    const guild = await store.getGuild(fight.guildId);
    if (!guild) return fight;
    const L = LEVEL.get(fight.level);
    const bonusPercent = levelGoldBonus(levelOf(guild).level) + raidBonusOf(guild, 'raidReward');
    const until = date(fight.weekEnd);
    const rewards = {};
    for (const f of fightersOf(fight)) {
      // Leaving, or going quiet, forfeits the reward. Dying does not: the dead stay and watch.
      if (f.left) continue;
      // One reward per player, level and week. Whoever has had theirs was helping.
      if (!(await store.takeClear(f.id, fight.level, until, fight._id, date(t)))) continue;
      const gold = goldFor(fight.level, f.lifetime, bonusPercent);
      const reward = { gold };
      await store.insertClaim({
        playerId: f.id, guildId: fight.guildId, kind: 'raid', item: '', qty: 0, gold, other: fight.boss.name, reason: `level${fight.level}`,
        state: 'pending', at: date(t), source: `raid:${fight._id}:${f.id}`,
      });
      if (L.extra === 'resources') {
        const res = resourceFor(f.skill, f.skillLevel, gold, random());
        if (res) {
          // Waits in the guild chest of the player's Marketplace until they collect it.
          await store.insertClaim({
            playerId: f.id, guildId: fight.guildId, kind: 'chest', item: res.item, qty: res.qty, gold: 0, other: fight.boss.name, reason: `level${fight.level}`,
            state: 'pending', at: date(t), source: `raidres:${fight._id}:${f.id}`,
          });
          reward.item = res.item;
          reward.qty = res.qty;
        }
      } else if (L.extra === 'player') {
        const recipe = STONE_BY_SKILL.get(f.skill);
        const kind = recipe?.intervalOnly ? 'interval' : recipe?.interval && random() < 0.5 ? 'interval' : 'xp';
        if (await store.awardStone(f.stone, 'l4', { kind, value: PLAYER_BONUS, at: t })) reward.l4 = { kind, value: PLAYER_BONUS };
      } else if (L.extra === 'guild') {
        const b = weeklyBonus(String(fight.guildId), fight.week);
        if (await store.awardStone(f.stone, 'l5', { id: b.id, value: b.value, at: t })) reward.l5 = { id: b.id, value: b.value };
      }
      rewards[f.id] = reward;
    }
    const first = await store.fightUpdate({ _id: fight._id, settled: { $ne: true } }, { $set: { settled: true, rewards } });
    if (!first) return (await store.getFight(fight._id)) ?? fight;
    // A raid's guild XP comes only from fights accepted here, and only for players who were rewarded.
    const n = Object.keys(rewards).length;
    if (n > 0) await store.addGuildXp(fight.guildId, L.xp * n, true);
    return first;
  }

  /** Removes a player from a raid: out of the waiting area, or marked as having left the fight. */
  async function removeFighter(fight, playerId, t) {
    if (!fight?.f?.[playerId]) return fight;
    if (fight.state === 'waiting') {
      const rest = fightersOf(fight).filter((f) => f.id !== playerId).sort((a, b) => a.joinedAt - b.joinedAt);
      if (!rest.length) {
        await store.deleteFight({ _id: fight._id, state: 'waiting' });
        await store.bumpRaid(fight.guildId);
        return null;
      }
      const after = await store.fightUpdate(
        { _id: fight._id, state: 'waiting' },
        { $unset: { [`f.${playerId}`]: '' }, $pull: { players: playerId }, $set: { leaderId: fight.leaderId === playerId ? rest[0].id : fight.leaderId } },
      );
      await store.bumpRaid(fight.guildId);
      return after ?? store.getFight(fight._id);
    }
    if (fight.state === 'fighting') {
      const after = await store.fightUpdate(
        { _id: fight._id, state: 'fighting' },
        { $set: { [`f.${playerId}.left`]: true, [`f.${playerId}.leftAt`]: t }, $pull: { players: playerId } },
      );
      return conclude(after ?? (await store.getFight(fight._id)) ?? fight, t);
    }
    return fight;
  }

  async function myFight(params, me) {
    const fight = await store.getFight(vId(params.fightId, 'raid_not_found', 'Raid'));
    if (!fight || String(fight.guildId) !== params.id) throw notFound('raid_not_found', 'Raid not found');
    return fight;
  }

  /** The monster a leader's game picked as the boss: game ids, and its name for games that lack it. */
  function readBoss(b) {
    if (b === null || typeof b !== 'object' || typeof b.id !== 'string' || !GAME_ID_RE.test(b.id) || b.id.length > 80
      || typeof b.area !== 'string' || !GAME_ID_RE.test(b.area) || b.area.length > 80
      || typeof b.name !== 'string' || !b.name.trim() || b.name.length > 60) {
      throw bad('invalid_raid', 'boss must have id and area (game ids) and a name of at most 60 characters');
    }
    return { id: b.id, area: b.area, name: b.name.replace(/[\p{Cc}\p{Bidi_Control}]/gu, '').trim() };
  }

  const h = {
    /** Everything the raid screens show for one guild. */
    async view({ me, params }) {
      const ctx = await memberCtx(params.id, me, { evenIfOff: true });
      const t = now();
      const { guild } = ctx;
      const [mine, tablet, live, cleared] = await Promise.all([
        store.stonesOf(me), store.tabletOf(ctx.gid), store.liveFightsOf([ctx.gid]), store.clearedLevels(me, date(t)),
      ]);
      const lv = levelOf(guild);
      const w = weekOf(guild, t);
      return {
        rev: guild.raidRev ?? 0,
        ...(featureOff(guild, 'raids') || tierBlocks(ctx.tier, 'raids') ? { off: true } : {}),
        unlocked: guild.raidUnlocked === true,
        level: lv.level,
        xp: lv.have,
        xpNeed: lv.need,
        goldBonus: levelGoldBonus(lv.level),
        weekEnd: w.end,
        weekly: weeklyBonus(String(ctx.gid), w.week).id,
        cleared,
        rules: {
          minParty: R.minParty, maxParty: R.maxParty, tabletSlots: R.tabletSlots, maxStones: R.maxStones, bonusCap: BONUS_CAP, playerBonus: PLAYER_BONUS,
          levels: LEVELS,
          // Guild XP for playing together: `togetherXp` for each `togetherMinutes`, times the guild mates on
          // the same action (at most `togetherMates`).
          togetherXp: TOGETHER.xp, togetherMinutes: TOGETHER.everyMs / 60_000, togetherMates: TOGETHER.maxMates,
        },
        recipes: STONES.map((s) => ({ skill: s.skill, name: s.name, gem: s.gem, ore: s.ore, qty: s.qty, skills: s.skills ?? [s.skill], interval: s.interval === true })),
        bonusList: GUILD_BONUSES,
        bonuses: bonusesOf(guild),
        stones: mine.map(stoneOut),
        tablet: tablet.map(stoneOut),
        fights: live.map((f) => fightOut(f, me, cleared)),
      };
    },

    // The player's game has already taken the gems and ore out of the bank. The same nonce always means
    // the same stone, so a request repeated after a lost reply makes only one.
    async createStone({ me, player, params, body }) {
      const ctx = await memberCtx(params.id, me);
      const recipe = STONE_BY_SKILL.get(body.skill);
      if (!recipe) throw bad('invalid_stone', 'There is no Raid Stone for that skill');
      if (typeof body.nonce !== 'string' || !NONCE_RE.test(body.nonce)) throw bad('invalid_stone', 'Missing stone id');
      const existing = await store.stoneByNonce(me, body.nonce);
      if (existing) return { stone: stoneOut(existing) };
      if ((await store.countStones(me)) >= R.maxStones) throw conflict('too_many_stones', `You can have at most ${R.maxStones} Raid Stones`);
      const doc = { ownerId: me, ownerName: player.name, skill: recipe.skill, madeIn: ctx.gid, tablet: null, l4: null, l5: null, nonce: body.nonce, createdAt: date() };
      const id = await store.insertStone(doc);
      if (id === false) return { stone: stoneOut(await store.stoneByNonce(me, body.nonce)) };
      // A guild's first stone is what unlocks its raids.
      await store.unlockRaids(ctx.gid);
      return { status: 201, body: { stone: stoneOut({ ...doc, _id: id }) } };
    },

    /** Throws away a stone the player is carrying. */
    async deleteStone({ me, params }) {
      const id = vId(params.stoneId, 'stone_not_found', 'Raid Stone');
      const fight = await store.liveFightOfPlayer(me);
      if (fight && String(fight.f?.[me]?.stone) === String(id)) throw conflict('stone_in_use', 'That Raid Stone is in a raid right now');
      if (!(await store.deleteStone(id, me))) throw notFound('stone_not_found', 'Raid Stone not found, or it is in a Guild Tablet');
      return { ok: true };
    },

    // `on: true` puts my stone into this guild's tablet; `on: false` takes it out. The guild's owner and
    // officers can also take anyone's stone out (it goes back to its owner).
    async tablet({ me, params, body }) {
      if (typeof body.on !== 'boolean') throw bad('invalid_body', 'on must be true or false');
      const ctx = await memberCtx(params.id, me, { evenIfOff: !body.on });
      const id = vId(body.stone, 'stone_not_found', 'Raid Stone');
      if (body.on) {
        const fight = await store.liveFightOfPlayer(me);
        if (fight && String(fight.f?.[me]?.stone) === String(id)) throw conflict('stone_in_use', 'That Raid Stone is in a raid right now');
        if ((await store.countTablet(ctx.gid)) >= R.tabletSlots) throw conflict('tablet_full', `The Guild Tablet holds ${R.tabletSlots} Raid Stones`);
        const placed = await store.placeStone(id, me, ctx.gid, date());
        if (!placed) throw notFound('stone_not_found', 'Raid Stone not found, or it is already in a Guild Tablet');
        // Two members filling the last slot at once: the later one is taken back out.
        if ((await store.countTablet(ctx.gid)) > R.tabletSlots) {
          await store.unplaceStones({ _id: id });
          throw conflict('tablet_full', `The Guild Tablet holds ${R.tabletSlots} Raid Stones`);
        }
      } else {
        const staff = ctx.rank === 'owner' || ctx.rank === 'officer';
        const moved = await store.unplaceStones({ _id: id, tablet: ctx.gid, ...(staff ? {} : { ownerId: me }) });
        if (!moved) throw notFound('stone_not_found', 'That Raid Stone is not in this Guild Tablet, or it is not yours');
      }
      await recountBonus(ctx.gid);
      return { ok: true, bonuses: bonusesOf(await store.getGuild(ctx.gid)) };
    },

    /** Opens a waiting area for one level. Whoever opens it leads it: they pick the boss and start the fight. */
    async open({ me, player, params, body }) {
      const ctx = await memberCtx(params.id, me);
      if (!ctx.guild.raidUnlocked) throw conflict('raids_locked', 'This guild has to create its first Raid Stone before it can raid');
      if (!LEVEL.has(body.level)) throw bad('invalid_raid', 'level must be 1 to 5');
      const boss = readBoss(body.boss);
      const t = now();
      const fighter = await fighterDoc(player, body, t);
      const cleared = await store.clearedLevels(me, date(t));
      fighter.helper = cleared.includes(body.level);
      const doc = {
        guildId: ctx.gid, level: body.level, state: 'waiting', leaderId: me,
        boss,
        players: [me], f: { [me]: fighter }, invited: [], createdAt: date(t), expireAt: date(t + R.lobbyMs),
      };
      doc._id = await store.insertFight(doc);
      await store.bumpRaid(ctx.gid);
      return { status: 201, body: { fight: fightOut(doc, me, cleared) } };
    },

    async join({ me, player, params, body }) {
      const ctx = await memberCtx(params.id, me);
      const fight = await myFight(params, me);
      if (fight.state !== 'waiting') throw conflict('raid_started', 'That raid has already started');
      const t = now();
      const fighter = await fighterDoc(player, body, t);
      const cleared = await store.clearedLevels(me, date(t));
      fighter.helper = cleared.includes(fight.level);
      // The party size is part of the condition, so two players cannot take the last place together.
      const after = await store.fightUpdate(
        { _id: fight._id, state: 'waiting', [`players.${R.maxParty - 1}`]: { $exists: false }, players: { $ne: me } },
        { $set: { [`f.${me}`]: fighter, expireAt: date(t + R.lobbyMs) }, $push: { players: me }, $pull: { invited: me } },
      );
      if (!after) throw conflict('raid_full', `That raid is full (${R.maxParty} players) or has just started`);
      await store.bumpRaid(ctx.gid);
      return { fight: fightOut(after, me, cleared) };
    },

    // Sends a Raid Request to guild mates who are online: all of them, or the ones named in `players`.
    async invite({ me, params, body }) {
      const ctx = await memberCtx(params.id, me);
      const fight = await myFight(params, me);
      if (fight.state !== 'waiting' || !fight.f?.[me]) throw conflict('raid_started', 'Only someone in the waiting area can send Raid Requests');
      const t = now();
      const only = Array.isArray(body.players) ? new Set(body.players.filter((p) => typeof p === 'string').slice(0, 100)) : null;
      const online = (await store.rosters([ctx.gid]))
        .filter((m) => m.playerId !== me && !fight.f[m.playerId] && t - ms(m.lastSeen) < R.onlineMs && (!only || only.has(m.playerId)))
        .map((m) => m.playerId);
      if (online.length) {
        await store.fightUpdate({ _id: fight._id, state: 'waiting' }, { $addToSet: { invited: { $each: online } } });
        await store.bumpRaid(ctx.gid);
      }
      return { ok: true, invited: online.length };
    },

    // The leader starts the fight. The boss is sized here, from what the fighters came in with.
    // The leader's game may name another boss here: one the weakest fighter in the party can take on.
    async start({ me, params, body }) {
      const ctx = await memberCtx(params.id, me);
      const fight = await myFight(params, me);
      if (fight.state !== 'waiting') throw conflict('raid_started', 'That raid has already started');
      if (fight.leaderId !== me) throw new HttpError(403, 'forbidden', 'Only the player who opened the raid can start it');
      const boss = body?.boss === undefined ? null : readBoss(body.boss);
      const t = now();
      // Someone who closed the game in the waiting area is not taken into the fight.
      const here = fightersOf(fight).filter((f) => t - f.lastAt <= R.gapMs || f.id === me);
      if (here.length < R.minParty) throw conflict('raid_too_small', `A raid needs at least ${R.minParty} players in the waiting area`);
      const L = LEVEL.get(fight.level);
      const guild = await store.startRaidEpoch(ctx.gid, date(t));
      const w = weekOf(guild, t);
      const damage = 1 + raidBonusOf(guild, 'raidDamage') / 100;
      const { maxHp, bossLevel } = sizeBoss(L, here);
      const set = { state: 'fighting', startedAt: date(t), maxHp, hp: maxHp, bossLevel, damage, week: w.week, weekEnd: w.end, invited: [], players: here.map((f) => f.id), expireAt: date(t + R.keepMs) };
      if (boss) set.boss = boss;
      const unset = {};
      for (const f of fightersOf(fight)) {
        if (here.some((x) => x.id === f.id)) set[`f.${f.id}.lastAt`] = t;
        else unset[`f.${f.id}`] = '';
      }
      const after = await store.fightUpdate(
        { _id: fight._id, state: 'waiting', players: { $size: fight.players.length } },
        { $set: set, ...(Object.keys(unset).length ? { $unset: unset } : {}) },
      );
      if (!after) throw conflict('conflict', 'The party just changed. Try again.');
      await store.bumpRaid(ctx.gid);
      return { fight: fightOut(after, me) };
    },

    // A fighter's report, every couple of seconds: the damage their game dealt since the last one and
    // their health. In the waiting area and after the fight it only says "I am still here". The reply is
    // the raid as the server has it.
    async tick({ me, params, body }) {
      let fight = await myFight(params, me);
      const mine = fight.f?.[me];
      if (!mine) throw new HttpError(403, 'not_in_raid', 'You are not in this raid');
      const t = now();
      if (fight.state === 'waiting') {
        fight = (await store.fightUpdate({ _id: fight._id, state: 'waiting' }, { $set: { [`f.${me}.lastAt`]: t, expireAt: date(t + R.lobbyMs) } }))
          ?? (await store.getFight(fight._id)) ?? fight;
      }
      if (fight.state === 'fighting') {
        const f = fight.f[me];
        if (!f.left && t - f.lastAt <= R.gapMs && body.dmg === undefined && body.hp === undefined && body.maxHp === undefined) {
          // "I am still here" with no figures: a game that was in the waiting area and has not heard yet that
          // the leader started. It learns it from this reply, and its next report carries figures.
          fight = (await store.fightUpdate({ _id: fight._id, state: 'fighting', [`f.${me}.lastAt`]: f.lastAt }, { $set: { [`f.${me}.lastAt`]: t } }))
            ?? (await store.getFight(fight._id)) ?? fight;
        } else if (!f.left && t - f.lastAt <= R.gapMs) {
          if (!isInt(body.dmg, 0, R.maxDamage)) throw bad('invalid_raid', 'dmg must be a whole number, 0 or more');
          if (!isInt(body.hp, 0, R.maxHp) || !isInt(body.maxHp, 1, R.maxHp)) throw bad('invalid_raid', 'hp and maxHp must be whole numbers');
          const allowed = Math.ceil(f.cap * (fight.damage ?? 1) * ((t - f.lastAt) / 1000) * R.slack);
          let dmg = f.alive ? body.dmg : 0;
          if (dmg > allowed) {
            await refuse('damage', me, { fightId: fight._id, guildId: fight.guildId, reported: dmg, accepted: allowed, overMs: t - f.lastAt, cap: f.cap });
            dmg = allowed;
          }
          const hp = Math.min(body.hp, body.maxHp);
          const died = f.alive && hp <= 0;
          const set = { [`f.${me}.lastAt`]: t, [`f.${me}.hp`]: f.alive ? hp : 0, [`f.${me}.maxHp`]: body.maxHp };
          if (died) {
            set[`f.${me}.alive`] = false;
            set[`f.${me}.diedAt`] = t;
          }
          // Matching on the last report's time means the same report sent twice counts once.
          const after = await store.fightUpdate(
            { _id: fight._id, state: 'fighting', [`f.${me}.lastAt`]: f.lastAt },
            { $set: set, $inc: { hp: -dmg, [`f.${me}.dmg`]: dmg } },
          );
          fight = after ?? (await store.getFight(fight._id)) ?? fight;
        }
        fight = await conclude(fight, t);
      }
      if (fight.state === 'won' && !fight.settled) fight = await settle(fight, t);
      return { now: t, fight: fightOut(fight, me) };
    },

    async leave({ me, params }) {
      const fight = await myFight(params, me);
      await removeFighter(fight, me, now());
      return { ok: true };
    },
  };

  return {
    handlers: h,
    /** For /sync: the raid state of each of my guilds, with the raids that are open or being fought. */
    async summaries(guildsOfMine, me, t) {
      const on = guildsOfMine.filter((g) => !featureOff(g, 'raids'));
      const live = await store.liveFightsOf(on.filter((g) => g.raidUnlocked).map((g) => g._id));
      return guildsOfMine.map((guild) => {
        if (featureOff(guild, 'raids')) return null;
        const lv = levelOf(guild);
        return {
          rev: guild.raidRev ?? 0,
          unlocked: guild.raidUnlocked === true,
          level: lv.level,
          weekEnd: weekOf(guild, t).end,
          bonuses: bonusesOf(guild),
          fights: live.filter((f) => String(f.guildId) === String(guild._id)).map((f) => ({
            id: String(f._id),
            level: f.level,
            state: f.state,
            leader: f.f?.[f.leaderId]?.name ?? '',
            boss: f.boss.name,
            players: f.players.length,
            mine: Boolean(f.f?.[me]) && !f.f[me].left,
            invited: (f.invited ?? []).includes(me),
          })),
        };
      });
    },
    /** A member left or was removed: their stones come out of the guild's tablet and they leave its raids. */
    async memberLeft(guildId, playerId) {
      if (await store.unplaceStones({ ownerId: playerId, tablet: guildId })) await recountBonus(guildId);
      const fight = await store.liveFightOfPlayer(playerId);
      if (fight && String(fight.guildId) === String(guildId)) await removeFighter(fight, playerId, now());
    },
    /** A player is going away altogether (banned, or deleting their data). */
    async playerGone(playerId, { deleteStones = false } = {}) {
      const fight = await store.liveFightOfPlayer(playerId);
      if (fight) await removeFighter(fight, playerId, now());
      const guildIds = await store.tabletGuildsOf(playerId);
      await store.purgeRaidOfPlayer(playerId);
      for (const gid of guildIds) await recountBonus(gid);
      if (deleteStones) await store.deleteStonesOf(playerId);
    },
    /** For the admin tools: what the limits turned down, newest first. */
    async refusals(playerId) {
      const rows = await store.listRefusals(playerId ? { playerId } : {}, 100);
      return rows.map(({ _id, at, fightId, guildId, ...rest }) => ({ at: ms(at), ...(fightId ? { fightId: String(fightId) } : {}), ...(guildId ? { guildId: String(guildId) } : {}), ...rest }));
    },
    routes: [
      ['GET', 'guilds/:id/raid', h.view],
      ['POST', 'guilds/:id/raid/stones', h.createStone],
      ['DELETE', 'raid/stones/:stoneId', h.deleteStone],
      ['POST', 'guilds/:id/raid/tablet', h.tablet],
      ['POST', 'guilds/:id/raid/fights', h.open],
      ['POST', 'guilds/:id/raid/fights/:fightId/join', h.join],
      ['POST', 'guilds/:id/raid/fights/:fightId/invite', h.invite],
      ['POST', 'guilds/:id/raid/fights/:fightId/start', h.start],
      ['POST', 'guilds/:id/raid/fights/:fightId/tick', h.tick, { bucket: 'raid' }],
      ['POST', 'guilds/:id/raid/fights/:fightId/leave', h.leave],
    ],
  };
}
