import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { MongoClient, ObjectId } from 'mongodb';
import { MongoMemoryServer } from 'mongodb-memory-server';
import { createApp } from '../src/app.js';
import { createFetchHandler } from '../src/http.js';
import { xpToNext } from '../src/raidData.js';
import { createStore } from '../src/store.js';

let mongod, client, db, store, fetchApi;

before(async () => {
  mongod = await MongoMemoryServer.create();
  client = new MongoClient(mongod.getUri());
  await client.connect();
  db = client.db('storagetest');
  store = createStore(db);
  await store.init();
  const app = createApp({
    store,
    limits: { rate: { register: [10_000, 3_600_000], write: [10_000, 60_000], read: [10_000, 60_000], sync: [10_000, 60_000] }, storage: { maxKinds: 3, maxQty: 1000 } },
  });
  fetchApi = createFetchHandler(async () => ({ handle: app.handle, ping: store.ping }));
});

after(async () => {
  await client?.close();
  await mongod?.stop();
});

let counter = 0;
const newSteamId = () => `765612021${String(++counter).padStart(8, '0')}`;
const nonce = () => randomBytes(8).toString('hex');

async function call(player, method, path, body) {
  const headers = { 'x-mod-protocol': '1' };
  if (player) headers.authorization = `Bearer ${player.id}:${player.key}`;
  const init = { method, headers };
  if (body !== undefined) {
    init.body = JSON.stringify(body);
    headers['content-type'] = 'application/json';
  }
  const res = await fetchApi(new Request(`https://guilds.test${path}`, init));
  return { status: res.status, body: await res.json() };
}
async function ok(player, method, path, body) {
  const r = await call(player, method, path, body);
  assert.ok(r.status === 200 || r.status === 201, `${method} ${path} -> ${r.status} ${JSON.stringify(r.body)}`);
  return r.body;
}
async function fails(status, code, player, method, path, body) {
  const r = await call(player, method, path, body);
  assert.equal(r.status, status, `${method} ${path} -> ${r.status} ${JSON.stringify(r.body)}`);
  assert.equal(r.body.error.code, code);
}
async function newPlayer(name) {
  const p = { id: newSteamId(), key: randomBytes(24).toString('hex'), name };
  await ok(null, 'POST', '/register', { steamId: p.id, name, key: p.key });
  return p;
}
/** Total guild raid XP that puts a guild exactly at `level`. */
const xpFor = (level) => Array.from({ length: level - 1 }, (_, i) => xpToNext(i + 1)).reduce((a, b) => a + b, 0);
/** A guild at `level` with an owner, a member and an outsider. */
async function guildAt(level) {
  const [owner, member, outsider] = [await newPlayer('Owner'), await newPlayer('Member'), await newPlayer('Outsider')];
  const { guild } = await ok(owner, 'POST', '/guilds', { name: `Store ${randomBytes(4).toString('hex')}`, description: '' });
  await ok(member, 'POST', `/guilds/${guild.id}/join`);
  await ok(owner, 'POST', `/guilds/${guild.id}/requests/${member.id}`, { accept: true });
  await db.collection('guilds').updateOne({ _id: new ObjectId(guild.id) }, { $set: { raidXp: xpFor(level) } });
  return { owner, member, outsider, guild, g: `/guilds/${guild.id}`, s: `/guilds/${guild.id}/storage` };
}
const claimsOf = async (p) => (await ok(p, 'POST', '/sync', {})).claims;
const view = (p, s) => ok(p, 'GET', s);
const held = async (p, s, id) => Object.fromEntries((await view(p, s)).stores.find((b) => b.id === id).items.map((i) => [i.item, i.qty]));

test('buildings open at guild levels 5, 10 and 15', async () => {
  const low = await guildAt(4);
  let v = await view(low.member, low.s);
  assert.equal(v.level, 4);
  assert.deepEqual(v.stores.map((b) => [b.id, b.level, b.unlocked]), [['granary', 5, false], ['armory', 10, false], ['treasury', 15, false]]);
  await fails(403, 'store_locked', low.member, 'POST', `${low.s}/granary/put`, { item: 'MelvorBase:Shrimp', qty: 1, nonce: nonce() });

  const mid = await guildAt(10);
  v = await view(mid.member, mid.s);
  assert.deepEqual(v.stores.map((b) => b.unlocked), [true, true, false]);
  await ok(mid.member, 'POST', `${mid.s}/armory/put`, { item: 'MelvorBase:Iron_Sword', qty: 1, nonce: nonce() });
  await fails(403, 'store_locked', mid.member, 'POST', `${mid.s}/treasury/put`, { gold: 5, nonce: nonce() });
  await fails(404, 'store_not_found', mid.member, 'POST', `${mid.s}/cellar/put`, { item: 'MelvorBase:Shrimp', qty: 1, nonce: nonce() });
  await fails(403, 'not_member', mid.outsider, 'GET', mid.s);
  await fails(403, 'not_member', mid.outsider, 'POST', `${mid.s}/granary/put`, { item: 'MelvorBase:Shrimp', qty: 1, nonce: nonce() });
});

test('putting in and taking out: counted once, never more than is there', async () => {
  const { owner, member, s } = await guildAt(5);
  const put = `${s}/granary/put`, take = `${s}/granary/take`;

  const n = nonce();
  await ok(owner, 'POST', put, { item: 'MelvorBase:Shrimp', qty: 10, nonce: n });
  await ok(owner, 'POST', put, { item: 'MelvorBase:Shrimp', qty: 10, nonce: n }); // a lost reply, sent again
  await ok(member, 'POST', put, { item: 'MelvorBase:Shrimp', qty: 5, nonce: nonce() });
  assert.deepEqual(await held(member, s, 'granary'), { 'MelvorBase:Shrimp': 15 });

  for (const body of [{ item: 'shrimp', qty: 1 }, { item: 'MelvorBase:Shrimp', qty: 0 }, { item: 'MelvorBase:Shrimp', qty: 1.5 }, { gold: 5 }]) {
    await fails(400, body.gold ? 'no_gold_here' : 'invalid_storage', member, 'POST', put, { ...body, nonce: nonce() });
  }
  await fails(400, 'invalid_storage', member, 'POST', put, { item: 'MelvorBase:Shrimp', qty: 1 });

  await fails(409, 'not_available', member, 'POST', take, { item: 'MelvorBase:Shrimp', qty: 16, nonce: nonce() });
  await fails(409, 'not_available', member, 'POST', take, { item: 'MelvorBase:Trout', qty: 1, nonce: nonce() });
  const t = nonce();
  const first = await ok(member, 'POST', take, { item: 'MelvorBase:Shrimp', qty: 6, nonce: t });
  const again = await ok(member, 'POST', take, { item: 'MelvorBase:Shrimp', qty: 6, nonce: t });
  assert.equal(again.claim.id, first.claim.id);
  assert.deepEqual(await held(owner, s, 'granary'), { 'MelvorBase:Shrimp': 9 });

  const claims = await claimsOf(member);
  assert.deepEqual(claims.map((c) => [c.kind, c.item, c.qty, c.gold, c.other, c.reason]), [['storage', 'MelvorBase:Shrimp', 6, 0, 'Granary', 'granary']]);
  await ok(member, 'POST', `/claims/${claims[0].id}/confirm`);
  assert.deepEqual(await claimsOf(member), []);
  assert.deepEqual(await claimsOf(owner), []);

  // Two members grabbing the last ones at once: only one gets them.
  const both = await Promise.all([owner, member].map((p) => call(p, 'POST', take, { item: 'MelvorBase:Shrimp', qty: 9, nonce: nonce() })));
  assert.deepEqual(both.map((r) => r.status).sort(), [201, 409]);
  assert.deepEqual(await held(owner, s, 'granary'), {});

  const v = await view(owner, s);
  assert.deepEqual(v.log.map((l) => [l.name, l.take, l.qty]).slice(-3), [['Member', true, 6], ['Member', false, 5], ['Owner', false, 10]]);
  assert.equal(v.log.length, 4);
});

test('a building is full at its limits; an emptied item frees its place', async () => {
  const { owner, s } = await guildAt(5);
  const put = `${s}/granary/put`;
  for (const item of ['A', 'B', 'C']) await ok(owner, 'POST', put, { item: `MelvorBase:${item}`, qty: 1, nonce: nonce() });
  await fails(409, 'store_full', owner, 'POST', put, { item: 'MelvorBase:D', qty: 1, nonce: nonce() });
  await ok(owner, 'POST', put, { item: 'MelvorBase:A', qty: 999, nonce: nonce() });
  await fails(409, 'store_full', owner, 'POST', put, { item: 'MelvorBase:A', qty: 1, nonce: nonce() });
  await ok(owner, 'POST', `${s}/granary/take`, { item: 'MelvorBase:B', qty: 1, nonce: nonce() });
  await ok(owner, 'POST', put, { item: 'MelvorBase:D', qty: 1, nonce: nonce() });
  assert.deepEqual(Object.keys(await held(owner, s, 'granary')).sort(), ['MelvorBase:A', 'MelvorBase:C', 'MelvorBase:D']);
});

test('the Treasury holds gold', async () => {
  const { owner, member, s } = await guildAt(15);
  await ok(owner, 'POST', `${s}/treasury/put`, { gold: 500, nonce: nonce() });
  await ok(owner, 'POST', `${s}/treasury/put`, { item: 'MelvorBase:Gold_Ring', qty: 2, nonce: nonce() });
  await fails(400, 'invalid_storage', owner, 'POST', `${s}/treasury/put`, { gold: 5, item: 'MelvorBase:Gold_Ring', qty: 1, nonce: nonce() });
  let t = (await view(member, s)).stores.find((b) => b.id === 'treasury');
  assert.equal(t.goldHeld, 500);
  assert.equal(t.gold, true);
  await fails(409, 'not_available', member, 'POST', `${s}/treasury/take`, { gold: 501, nonce: nonce() });
  await ok(member, 'POST', `${s}/treasury/take`, { gold: 200, nonce: nonce() });
  t = (await view(member, s)).stores.find((b) => b.id === 'treasury');
  assert.equal(t.goldHeld, 300);
  assert.deepEqual((await claimsOf(member)).map((c) => [c.kind, c.item, c.qty, c.gold]), [['storage', '', 0, 200]]);
});

test('off for the guild or for a tier: nothing in or out, contents kept', async () => {
  const { owner, member, g, s } = await guildAt(5);
  const body = () => ({ item: 'MelvorBase:Shrimp', qty: 1, nonce: nonce() });
  await ok(owner, 'POST', `${s}/granary/put`, body());
  const before = (await ok(member, 'POST', '/sync', {})).guilds[0].storageRev;
  assert.equal(before, 1);

  const { tier } = await ok(owner, 'POST', `${g}/tiers`, { name: 'Recruit', features: { storage: false } });
  await ok(owner, 'POST', `${g}/members/${member.id}/tier`, { tier: tier.id });
  assert.deepEqual(await view(member, s).then((v) => [v.off, v.stores]), [true, []]);
  await fails(403, 'tier_off', member, 'POST', `${s}/granary/put`, body());
  await fails(403, 'tier_off', member, 'POST', `${s}/granary/take`, body());
  await ok(owner, 'POST', `${s}/granary/take`, body());

  await ok(owner, 'POST', `${s}/granary/put`, body());
  await ok(owner, 'PATCH', g, { features: { storage: false } });
  await fails(403, 'feature_off', owner, 'POST', `${s}/granary/take`, body());
  assert.equal((await view(owner, s)).off, true);
  await ok(owner, 'PATCH', g, { features: { storage: true } });
  assert.deepEqual(await held(owner, s, 'granary'), { 'MelvorBase:Shrimp': 1 });
});

test('disbanding a guild removes what it stored', async () => {
  const { owner, guild, g, s } = await guildAt(5);
  await ok(owner, 'POST', `${s}/granary/put`, { item: 'MelvorBase:Shrimp', qty: 1, nonce: nonce() });
  await ok(owner, 'DELETE', g);
  assert.equal(await db.collection('storage').countDocuments({ guildId: new ObjectId(guild.id) }), 0);
  assert.equal(await db.collection('storageLog').countDocuments({ guildId: new ObjectId(guild.id) }), 0);
});
