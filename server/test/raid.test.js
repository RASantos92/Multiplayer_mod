import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { MongoClient } from 'mongodb';
import { MongoMemoryServer } from 'mongodb-memory-server';
import { createApp } from '../src/app.js';
import { createFetchHandler } from '../src/http.js';
import { goldFor } from '../src/raid.js';
import { GEM_COST, LEVELS, STONES, resourceFor } from '../src/raidData.js';
import { guildLevel, levelGoldBonus, xpToNext } from '../src/guildLevel.js';
import { createStore } from '../src/store.js';

let mongod, client, store, fetchApi, looseApi;
let clock = Date.parse('2026-12-01T00:00:00Z'); // tests move this forward
let roll = 0; // what "random" rewards roll

const RATE = { register: [10_000, 3_600_000], write: [100_000, 60_000], read: [100_000, 60_000], sync: [100_000, 60_000], raid: [100_000, 60_000], admin: [10_000, 3_600_000] };

before(async () => {
  mongod = await MongoMemoryServer.create();
  client = new MongoClient(mongod.getUri());
  await client.connect();
  store = createStore(client.db('raidtest'));
  await store.init();
  const make = (limits) => {
    const app = createApp({ store, now: () => clock, random: () => roll, config: { adminKey: 'admin-key' }, limits: { rate: RATE, ...limits } });
    return createFetchHandler(async () => ({ handle: app.handle, ping: store.ping }));
  };
  fetchApi = make({});
  // The same server with the damage cap opened wide, to reach what the cap normally makes impossible.
  looseApi = make({ raid: { slack: 1000 } });
});

after(async () => {
  await client?.close();
  await mongod?.stop();
});

// ---------- helpers ----------

let counter = 0;
const newSteamId = () => `765612021${String(++counter).padStart(8, '0')}`;

async function call(player, method, path, body, { api = fetchApi, headers: extra = {} } = {}) {
  const headers = { 'x-mod-protocol': '1', ...extra };
  if (player) headers.authorization = `Bearer ${player.id}:${player.key}`;
  const init = { method, headers };
  if (body !== undefined) {
    init.body = JSON.stringify(body);
    headers['content-type'] = 'application/json';
  }
  const res = await api(new Request(`https://guilds.test${path}`, init));
  return { status: res.status, body: await res.json() };
}
async function ok(player, method, path, body, opts) {
  const r = await call(player, method, path, body, opts);
  assert.ok(r.status === 200 || r.status === 201, `${method} ${path} -> ${r.status} ${JSON.stringify(r.body)}`);
  return r.body;
}
async function fails(status, code, player, method, path, body, opts) {
  const r = await call(player, method, path, body, opts);
  assert.equal(r.status, status, `${method} ${path} -> ${r.status} ${JSON.stringify(r.body)}`);
  assert.equal(r.body.error.code, code);
}
async function newPlayer(name) {
  const p = { id: newSteamId(), key: randomBytes(24).toString('hex'), name };
  await ok(null, 'POST', '/register', { steamId: p.id, name, key: p.key });
  return p;
}
const nonce = () => randomBytes(8).toString('hex');

/** A guild of `n` members (the first owns it), each carrying one stone of `skill`. */
async function party(n = 2, skill = 'Fishing') {
  const players = [];
  for (let i = 0; i < n; i++) players.push(await newPlayer(`Raider${i + 1}`));
  const { guild } = await ok(players[0], 'POST', '/guilds', { name: `Raid ${randomBytes(4).toString('hex')}`, description: '' });
  for (const p of players.slice(1)) {
    await ok(p, 'POST', `/guilds/${guild.id}/join`);
    await ok(players[0], 'POST', `/guilds/${guild.id}/requests/${p.id}`, { accept: true });
  }
  const r = `/guilds/${guild.id}/raid`;
  for (const p of players) p.stone = (await ok(p, 'POST', `${r}/stones`, { skill, nonce: nonce() })).stone.id;
  return { players, guild, r, g: `/guilds/${guild.id}` };
}
const BOSS = { id: 'MelvorBase:SavageDireWolf', area: 'MelvorBase:ToweringDivide', name: 'Savage Dire Wolf' };
const entry = (p, over = {}) => ({ stone: p.stone, combat: { level: 50, dps: 100, maxHp: 500 }, gold: 100_000_000, skillLevel: 60, ...over });

/** Opens a raid at `level` with everyone in it and starts it. Returns its path and the started fight. */
async function begin({ players, r }, level, over = {}) {
  const [leader, ...rest] = players;
  const { fight } = await ok(leader, 'POST', `${r}/fights`, { level, boss: BOSS, ...entry(leader, over) });
  const path = `${r}/fights/${fight.id}`;
  for (const p of rest) await ok(p, 'POST', `${path}/join`, entry(p, over));
  return { path, fight: (await ok(leader, 'POST', `${path}/start`)).fight };
}
/** Everyone reports honest damage every two seconds until the raid is over. Returns the last view. */
async function fightOn(players, path, { dps = 100, hp = 400, api = fetchApi } = {}) {
  let last;
  for (let i = 0; i < 2000; i++) {
    clock += 2000;
    for (const p of players) last = (await ok(p, 'POST', `${path}/tick`, { dmg: dps * 2, hp, maxHp: 500 }, { api })).fight;
    if (last.state !== 'fighting') return last;
  }
  throw new Error('the raid never ended');
}
const claimsOf = async (p) => (await ok(p, 'POST', '/sync', {})).claims;
const viewOf = (p, r) => ok(p, 'GET', r);

// ---------- tests ----------

test('guild level: 99 levels, 25 XP more each up to level 10, then 8% more each', () => {
  assert.deepEqual(guildLevel(0), { level: 1, have: 0, need: 100 });
  assert.deepEqual(guildLevel(99), { level: 1, have: 99, need: 100 });
  assert.deepEqual(guildLevel(100), { level: 2, have: 0, need: 125 });
  assert.deepEqual([9, 10, 11, 12, 13].map(xpToNext), [300, 325, 350, 380, 410]);
  assert.equal(xpToNext(98), 283_905);
  let total = 0;
  for (let l = 1; l < 99; l++) total += xpToNext(l);
  assert.equal(total, 3_830_475);
  assert.deepEqual(guildLevel(total), { level: 99, have: 0, need: 0 });
  assert.equal(guildLevel(total * 10).level, 99);
  assert.equal(levelGoldBonus(4), 0);
  assert.equal(levelGoldBonus(5), 1);
  assert.equal(levelGoldBonus(95), 19);
});

test('gold: a share of lifetime gold, raised by bonuses, between the level\'s floor and ceiling', () => {
  assert.equal(goldFor(1, 100_000_000, 0), 50_000); // 0.05%
  assert.equal(goldFor(5, 100_000_000, 0), 500_000); // 0.5%
  assert.equal(goldFor(1, 100_000_000, 19), 59_500);
  assert.equal(goldFor(1, 0, 0), 500); // floor
  assert.equal(goldFor(5, 1e12, 25), 2_500_000); // ceiling, bonuses or not
  assert.deepEqual(LEVELS.map((l) => l.pct), [0.05, 0.1, 0.2, 0.3, 0.5]);
});

test('level 3 resources: only what the skill level has unlocked, worth the gold', () => {
  assert.equal(resourceFor('Combat', 99, 1000, 0), null);
  assert.deepEqual(resourceFor('Fishing', 1, 1000, 0.99), { item: 'MelvorBase:RawShrimp', qty: 200 });
  // A level 60 fisher gets one of the three best they can catch, never a whale.
  const got = new Set([0, 0.4, 0.99].map((r) => resourceFor('Fishing', 60, 10_000, r).item));
  assert.deepEqual([...got].sort(), ['MelvorBase:RawGlowfin', 'MelvorBase:RawLobster', 'MelvorBase:RawSeaBream']);
  assert.equal(resourceFor('Fishing', 99, 9000, 0.99).item, 'MelvorBase:RawWhale');
  assert.equal(resourceFor('Fishing', 99, 9000, 0.99).qty, 2);
  assert.equal(resourceFor('Fishing', 99, 10, 0.99).qty, 1);
});

test('stones: a recipe for every stone, made once per nonce, and the first one unlocks the guild\'s raids', async () => {
  const owner = await newPlayer('Owner');
  const outsider = await newPlayer('Outsider');
  const { guild } = await ok(owner, 'POST', '/guilds', { name: `Stones ${nonce().slice(0, 6)}`, description: '' });
  const r = `/guilds/${guild.id}/raid`;

  let view = await viewOf(owner, r);
  assert.equal(view.unlocked, false);
  assert.equal(view.recipes.length, STONES.length);
  const fishing = view.recipes.find((s) => s.skill === 'Fishing');
  assert.deepEqual([fishing.gem, fishing.ore, fishing.qty], ['MelvorBase:UncutSapphire', 'MelvorBase:RuniteOre', GEM_COST.UncutSapphire]);
  assert.equal(view.recipes.find((s) => s.gem === 'MelvorBase:UncutEmerald').qty, 500);
  assert.equal(new Set(view.recipes.map((s) => `${s.gem}+${s.ore}`)).size, STONES.length, 'every stone has its own combination');
  assert.equal((await ok(owner, 'POST', '/sync', {})).guilds[0].raid.unlocked, false);

  await fails(409, 'raids_locked', owner, 'POST', `${r}/fights`, { level: 1, boss: BOSS, stone: '0'.repeat(24), combat: { level: 1, dps: 1, maxHp: 10 } });
  await fails(400, 'invalid_stone', owner, 'POST', `${r}/stones`, { skill: 'Juggling', nonce: nonce() });
  await fails(400, 'invalid_stone', owner, 'POST', `${r}/stones`, { skill: 'Fishing' });
  await fails(403, 'not_member', outsider, 'POST', `${r}/stones`, { skill: 'Fishing', nonce: nonce() });

  const n = nonce();
  const first = await call(owner, 'POST', `${r}/stones`, { skill: 'Fishing', nonce: n });
  assert.equal(first.status, 201);
  const again = await ok(owner, 'POST', `${r}/stones`, { skill: 'Fishing', nonce: n });
  assert.equal(again.stone.id, first.body.stone.id);

  view = await viewOf(owner, r);
  assert.equal(view.unlocked, true);
  assert.deepEqual(view.stones.map((s) => [s.skill, s.l4, s.l5, s.tablet]), [['Fishing', null, null, null]]);
  assert.equal((await ok(owner, 'POST', '/sync', {})).guilds[0].raid.unlocked, true);

  await ok(owner, 'DELETE', `/raid/stones/${first.body.stone.id}`);
  assert.equal((await viewOf(owner, r)).stones.length, 0);
  assert.equal((await viewOf(owner, r)).unlocked, true, 'the guild stays unlocked');
});

test('a raid: waiting area, at least two players, the server holds the boss and pays each player once a week', async () => {
  const p = await party(3);
  const [a, b, c] = p.players;
  const outsider = await newPlayer('Outsider');

  const { fight } = await ok(a, 'POST', `${p.r}/fights`, { level: 1, boss: BOSS, ...entry(a) });
  const path = `${p.r}/fights/${fight.id}`;
  assert.equal(fight.state, 'waiting');
  // The waiting area shows the boss as it would be for whoever is here: one fighter so far.
  assert.deepEqual([fight.maxHp, fight.hp, fight.bossLevel], [100 * 90, 100 * 90, 50]);
  await fails(409, 'already_raiding', a, 'POST', `${p.r}/fights`, { level: 2, boss: BOSS, ...entry(a) });
  await fails(409, 'raid_too_small', a, 'POST', `${path}/start`);
  await fails(403, 'not_member', outsider, 'POST', `${path}/join`, entry(a));
  await fails(404, 'stone_not_found', b, 'POST', `${path}/join`, entry(a)); // someone else's stone

  // A Raid Request reaches guild mates who are online, through /sync.
  await ok(b, 'POST', '/sync', {});
  assert.equal((await ok(a, 'POST', `${path}/invite`, {})).invited, 2);
  const seen = (await ok(b, 'POST', '/sync', {})).guilds[0].raid.fights;
  assert.deepEqual(seen.map((f) => [f.level, f.state, f.leader, f.boss, f.players, f.invited, f.mine]), [[1, 'waiting', 'Raider1', 'Savage Dire Wolf', 1, true, false]]);

  const joined = (await ok(b, 'POST', `${path}/join`, entry(b))).fight;
  assert.deepEqual([joined.state, joined.maxHp, joined.bossLevel], ['waiting', 2 * 100 * 90, 50]);
  await fails(403, 'forbidden', b, 'POST', `${path}/start`);
  await fails(400, 'invalid_raid', a, 'POST', `${path}/start`, { boss: { id: 'nope', area: 'MelvorBase:Forest', name: 'X' } });
  // The leader's game may swap the boss for one the whole party can take on.
  const started = (await ok(a, 'POST', `${path}/start`, { boss: { id: 'MelvorBase:Wolf', area: 'MelvorBase:Forest', name: 'Wolf' } })).fight;
  assert.equal(started.state, 'fighting');
  assert.deepEqual(started.boss, { id: 'MelvorBase:Wolf', area: 'MelvorBase:Forest', name: 'Wolf' });
  // Two fighters of 100 damage per second, 90 seconds, level 1 multiplier 1.
  assert.equal(started.maxHp, 2 * 100 * 90);
  assert.equal(started.bossLevel, 50);
  await fails(409, 'raid_started', c, 'POST', `${path}/join`, entry(c));
  await fails(403, 'not_in_raid', c, 'POST', `${path}/tick`, { dmg: 0, hp: 1, maxHp: 1 });
  // A game still showing the waiting area reports without figures: that is how it hears the fight started.
  const heard = (await ok(b, 'POST', `${path}/tick`, {})).fight;
  assert.equal(heard.state, 'fighting');
  assert.deepEqual(heard.fighters.map((f) => [f.name, f.left]), [['Raider1', false], ['Raider2', false]]);

  clock += 2000;
  const one = (await ok(a, 'POST', `${path}/tick`, { dmg: 200, hp: 480, maxHp: 500 })).fight;
  assert.equal(one.hp, 18_000 - 200);
  assert.deepEqual(one.fighters.map((f) => [f.name, f.hp, f.alive, f.left, f.damage]), [['Raider1', 480, true, false, 200], ['Raider2', 500, true, false, 0]]);
  await ok(b, 'POST', `${path}/tick`, { dmg: 200, hp: 500, maxHp: 500 });

  const end = await fightOn([a, b], path);
  assert.equal(end.state, 'won');
  assert.equal(end.hp, 0);
  assert.deepEqual(end.reward, { gold: 50_000 });

  for (const who of [a, b]) {
    const claims = await claimsOf(who);
    assert.deepEqual(claims.map((cl) => [cl.kind, cl.gold, cl.other, cl.reason]), [['raid', 50_000, 'Wolf', 'level1']]);
    await ok(who, 'POST', `/claims/${claims[0].id}/confirm`);
    assert.equal((await claimsOf(who)).length, 0);
  }
  let view = await viewOf(a, p.r);
  assert.deepEqual(view.cleared, [1]);
  assert.equal(view.xp, 20, 'guild raid XP: 10 for each rewarded player');
  assert.ok(view.weekEnd > clock, 'the guild\'s week started with its first raid');
  assert.equal(view.fights.length, 0);

  // The same week: a and b have had level 1. They can help c, who is paid; they are not, and bring no XP.
  const second = await begin({ players: [a, b, c], r: p.r }, 1);
  assert.deepEqual(second.fight.fighters.map((f) => f.helper), [true, true, false]);
  assert.equal((await fightOn([a, b, c], second.path)).state, 'won');
  assert.equal((await claimsOf(a)).length, 0);
  assert.equal((await claimsOf(c)).length, 1);
  view = await viewOf(a, p.r);
  assert.equal(view.xp, 30);

  // A new week: everyone is paid again.
  clock = view.weekEnd + 1000;
  assert.deepEqual((await viewOf(a, p.r)).cleared, []);
  const third = await begin({ players: [a, b], r: p.r }, 1);
  assert.equal((await fightOn([a, b], third.path)).state, 'won');
  assert.equal((await claimsOf(a)).length, 1);
});

test('damage is capped by what the fighter came in with, and a repeated report counts once', async () => {
  const p = await party(2);
  const [a, b] = p.players;
  const { path, fight } = await begin(p, 1);
  clock += 2000;
  // 100 damage per second for 2 seconds, with half as much again allowed for luck: 300 at most.
  const hit = (await ok(a, 'POST', `${path}/tick`, { dmg: 5000, hp: 500, maxHp: 500 })).fight;
  assert.equal(hit.hp, fight.maxHp - 300);
  // Reports that arrive together (no time between them) add nothing.
  const twice = (await ok(a, 'POST', `${path}/tick`, { dmg: 5000, hp: 500, maxHp: 500 })).fight;
  assert.equal(twice.hp, fight.maxHp - 300);
  await fails(400, 'invalid_raid', a, 'POST', `${path}/tick`, { dmg: -1, hp: 500, maxHp: 500 });
  await fails(400, 'invalid_raid', a, 'POST', `${path}/tick`, { dmg: 1.5, hp: 500, maxHp: 500 });

  const { refusals } = await ok(null, 'POST', '/admin/raid-refusals', { steamId: a.id }, { headers: { 'x-admin-key': 'admin-key' } });
  assert.deepEqual(refusals.filter((x) => x.kind === 'damage').map((x) => [x.reported, x.accepted]).sort((x, y) => x[1] - y[1]), [[5000, 0], [5000, 300]]);
  await fails(401, 'unauthorized', null, 'POST', '/admin/raid-refusals', {}, { headers: { 'x-admin-key': 'wrong' } });
  await ok(b, 'POST', `${path}/leave`);
});

test('a boss that falls faster than its health allows does not count', async () => {
  const p = await party(2);
  const [a, b] = p.players;
  const { path, fight } = await begin(p, 1);
  clock += 2000;
  await ok(b, 'POST', `${path}/tick`, { dmg: 0, hp: 500, maxHp: 500 }, { api: looseApi });
  const end = (await ok(a, 'POST', `${path}/tick`, { dmg: fight.maxHp, hp: 500, maxHp: 500 }, { api: looseApi })).fight;
  assert.equal(end.state, 'void');
  assert.equal(end.reason, 'too_fast');
  assert.equal((await claimsOf(a)).length, 0);
  assert.equal((await viewOf(a, p.r)).xp, 0);
  assert.deepEqual((await viewOf(a, p.r)).cleared, []);
});

test('dying, leaving and going quiet: the dead stay and are paid, leavers are not, a wipe loses', async () => {
  const p = await party(3);
  const [a, b, c] = p.players;
  let { path } = await begin(p, 1);

  clock += 2000;
  // b dies: still in the raid, watching. Their damage no longer counts.
  let v = (await ok(b, 'POST', `${path}/tick`, { dmg: 200, hp: 0, maxHp: 500 })).fight;
  assert.deepEqual(v.fighters.map((f) => [f.alive, f.left]), [[true, false], [false, false], [true, false]]);
  clock += 2000;
  const before = (await ok(a, 'POST', `${path}/tick`, { dmg: 0, hp: 500, maxHp: 500 })).fight.hp;
  v = (await ok(b, 'POST', `${path}/tick`, { dmg: 200, hp: 300, maxHp: 500 })).fight;
  assert.equal(v.hp, before, 'a dead fighter deals no damage');
  assert.equal(v.fighters[1].alive, false, 'and does not come back');
  // c leaves.
  await ok(c, 'POST', `${path}/leave`);
  v = (await ok(a, 'POST', `${path}/tick`, { dmg: 0, hp: 500, maxHp: 500 })).fight;
  assert.deepEqual(v.fighters.map((f) => f.left), [false, false, true]);

  const end = await fightOn([a, b], path, { dps: 100 });
  assert.equal(end.state, 'won');
  assert.equal((await claimsOf(a)).length, 1);
  assert.equal((await claimsOf(b)).length, 1, 'the dead fighter stayed, so they are paid');
  assert.equal((await claimsOf(c)).length, 0, 'the leaver is not');
  assert.equal((await viewOf(a, p.r)).xp, 20);

  // Level 2: a goes quiet (no report for longer than the gap), then b dies. Nobody is left standing.
  ({ path } = await begin({ players: [a, b], r: p.r }, 2));
  clock += 2000;
  await ok(a, 'POST', `${path}/tick`, { dmg: 200, hp: 500, maxHp: 500 });
  await ok(b, 'POST', `${path}/tick`, { dmg: 200, hp: 500, maxHp: 500 });
  for (let i = 0; i < 10; i++) {
    clock += 2000;
    v = (await ok(b, 'POST', `${path}/tick`, { dmg: 200, hp: 500, maxHp: 500 })).fight;
  }
  assert.deepEqual(v.fighters.map((f) => f.left), [true, false]);
  // Coming back does not undo it.
  v = (await ok(a, 'POST', `${path}/tick`, { dmg: 200, hp: 500, maxHp: 500 })).fight;
  assert.equal(v.fighters[0].left, true);
  clock += 2000;
  v = (await ok(b, 'POST', `${path}/tick`, { dmg: 200, hp: 0, maxHp: 500 })).fight;
  assert.equal(v.state, 'lost');
  assert.equal(v.reason, 'wiped');
  assert.equal((await claimsOf(b)).length, 1, 'nothing new for a lost raid');
});

test('levels 3, 4 and 5: resources in the guild chest, a player bonus and a guild bonus on the stone', async () => {
  const p = await party(2, 'Fishing');
  const [a, b] = p.players;

  roll = 0.99;
  let { path } = await begin(p, 3);
  assert.equal((await ok(a, 'POST', `${path}/tick`, { dmg: 0, hp: 500, maxHp: 500 })).fight.maxHp, Math.round(2 * 100 * 150 * 1.05));
  assert.equal((await fightOn([a, b], path)).state, 'won');
  let claims = await claimsOf(a);
  // 0.2% of 100,000,000 is 200,000 gold, and Sea Bream (level 55, worth 84) to the same value.
  assert.deepEqual(claims.map((cl) => [cl.kind, cl.gold, cl.item, cl.qty]), [['raid', 200_000, '', 0], ['chest', 0, 'MelvorBase:RawSeaBream', 2380]]);
  for (const cl of claims) await ok(a, 'POST', `/claims/${cl.id}/confirm`);

  roll = 0;
  ({ path } = await begin(p, 4));
  assert.equal((await fightOn([a, b], path)).state, 'won');
  let mine = (await viewOf(a, p.r)).stones[0];
  assert.deepEqual([mine.l4.kind, mine.l4.value, mine.l5], ['interval', 5, null]);

  ({ path } = await begin(p, 5));
  const end = await fightOn([a, b], path);
  assert.equal(end.state, 'won');
  let view = await viewOf(a, p.r);
  mine = view.stones[0];
  assert.equal(mine.l5.id, view.weekly, 'the bonus is the one picked for this guild this week');
  assert.ok(view.bonusList.some((x) => x.id === mine.l5.id && x.value === mine.l5.value));
  assert.deepEqual(view.cleared.sort(), [3, 4, 5]);
  // 2 players x (40 + 70 + 120) = 460 XP: levels 1 to 3 take 100 + 125 + 150.
  assert.deepEqual([view.level, view.xp], [4, 85]);

  // The guild bonus only counts while the stone is in the tablet, and a stone in the tablet cannot raid.
  assert.deepEqual(view.bonuses, []);
  const placed = await ok(a, 'POST', `${p.r}/tablet`, { stone: a.stone, on: true });
  assert.deepEqual(placed.bonuses, [{ id: mine.l5.id, value: mine.l5.value }]);
  view = await viewOf(b, p.r);
  assert.deepEqual(view.tablet.map((s) => [s.ownerName, s.skill, s.l5.id]), [['Raider1', 'Fishing', mine.l5.id]]);
  assert.deepEqual((await ok(b, 'POST', '/sync', {})).guilds[0].raid.bonuses, [{ id: mine.l5.id, value: mine.l5.value }]);
  await fails(409, 'stone_in_tablet', a, 'POST', `${p.r}/fights`, { level: 1, boss: BOSS, ...entry(a) });
  await fails(404, 'stone_not_found', a, 'DELETE', `/raid/stones/${a.stone}`);
  await fails(404, 'stone_not_found', b, 'POST', `${p.r}/tablet`, { stone: a.stone, on: false }); // a member cannot take someone else's out
  // An officer manages the tablet: they can take anyone's stone out, and it stays its owner's.
  await ok(a, 'POST', `${p.g}/members/${b.id}/rank`, { rank: 'officer' });
  await ok(b, 'POST', `${p.r}/tablet`, { stone: a.stone, on: false });
  assert.deepEqual((await viewOf(a, p.r)).tablet, []);
  assert.deepEqual((await viewOf(a, p.r)).stones.map((s) => [s.id, s.tablet]), [[a.stone, null]]);
  await fails(404, 'stone_not_found', b, 'POST', `${p.r}/tablet`, { stone: a.stone, on: true }); // but not put someone else's in
  await ok(a, 'POST', `${p.r}/tablet`, { stone: a.stone, on: true });
  await ok(a, 'POST', `${p.g}/members/${b.id}/rank`, { rank: 'member' });

  // Leaving the guild takes the stone out again.
  await ok(b, 'POST', `${p.r}/tablet`, { stone: b.stone, on: true });
  await ok(b, 'POST', `${p.g}/leave`);
  view = await viewOf(a, p.r);
  assert.deepEqual(view.tablet.map((s) => s.ownerName), ['Raider1']);
  await ok(a, 'POST', `${p.r}/tablet`, { stone: a.stone, on: false });
  assert.deepEqual((await viewOf(a, p.r)).bonuses, []);
});

test('lifetime gold: taken as reported at first, then it cannot fall and only grows so fast', async () => {
  const p = await party(2);
  const [a, b] = p.players;
  const goldOf = async (id) => (await store.getPlayer(id)).raidGold.v;

  let { path } = await begin(p, 1, { gold: 10_000_000 });
  assert.equal(await goldOf(a.id), 10_000_000);
  await ok(a, 'POST', `${path}/leave`);
  await ok(b, 'POST', `${path}/leave`);

  // Lower than before: the old value stands.
  ({ path } = await begin(p, 1, { gold: 5_000_000 }));
  assert.equal(await goldOf(a.id), 10_000_000);
  await ok(a, 'POST', `${path}/leave`);
  await ok(b, 'POST', `${path}/leave`);

  // A day later, a hundred times as much: a day's growth is at most a quarter of the value.
  clock += 24 * 60 * 60 * 1000;
  ({ path } = await begin(p, 1, { gold: 1_000_000_000 }));
  assert.equal(await goldOf(a.id), 12_500_000);
  const end = await fightOn([a, b], path);
  assert.equal(end.reward.gold, 6250); // 0.05% of the accepted value, not of the reported one

  const { refusals } = await ok(null, 'POST', '/admin/raid-refusals', { steamId: a.id }, { headers: { 'x-admin-key': 'admin-key' } });
  assert.deepEqual(refusals.map((x) => x.kind).sort(), ['gold_decreased', 'gold_growth']);
});

test('switched off: nobody can raid, the tablet gives nothing, and it all comes back when switched on', async () => {
  const p = await party(2);
  const [a, b] = p.players;
  await ok(a, 'PATCH', p.g, { features: { raids: false } });
  assert.equal((await ok(b, 'POST', '/sync', {})).guilds[0].raid, undefined);
  assert.equal((await viewOf(b, p.r)).off, true);
  await fails(403, 'feature_off', b, 'POST', `${p.r}/stones`, { skill: 'Mining', nonce: nonce() });
  await fails(403, 'feature_off', b, 'POST', `${p.r}/fights`, { level: 1, boss: BOSS, ...entry(b) });
  await fails(403, 'feature_off', b, 'POST', `${p.r}/tablet`, { stone: b.stone, on: true });
  await ok(a, 'PATCH', p.g, { features: { raids: true } });
  assert.equal((await ok(b, 'POST', '/sync', {})).guilds[0].raid.unlocked, true);
  assert.equal((await viewOf(b, p.r)).stones.length, 1);
});

test('the waiting area: leaving passes the lead on, the last one out closes it, and it holds five', async () => {
  const p = await party(6);
  const [a, b, c, d, e, f] = p.players;
  const { fight } = await ok(a, 'POST', `${p.r}/fights`, { level: 1, boss: BOSS, ...entry(a) });
  const path = `${p.r}/fights/${fight.id}`;
  for (const who of [b, c, d, e]) await ok(who, 'POST', `${path}/join`, entry(who));
  await fails(409, 'raid_full', f, 'POST', `${path}/join`, entry(f));
  await ok(a, 'POST', `${path}/leave`);
  let v = (await ok(b, 'POST', `${path}/tick`, {})).fight;
  assert.equal(v.leaderId, b.id);
  assert.equal(v.fighters.length, 4);
  for (const who of [b, c, d, e]) await ok(who, 'POST', `${path}/leave`);
  await fails(404, 'raid_not_found', b, 'POST', `${path}/tick`, {});
  assert.equal((await viewOf(a, p.r)).fights.length, 0);
});
