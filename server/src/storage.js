// Shared Storage handlers: buildings (Granary, Armory, Treasury) that hold items and gold for the whole
// guild. A building opens when the guild reaches its guild raid level (see storageData.js).
//
// As with the marketplace, the server is the ledger and never sees anyone's bank:
//   put in    the member's game removes the items (or gold) from the bank, then POSTs the deposit. The
//             request carries an id (nonce) so it can be sent again after a lost reply without counting twice.
//   take out  the amount comes off the building here, and the member gets a `storage` claim that their
//             game applies to the bank and confirms, like everything else the server holds for a player.
//
// Who may use it: any member, unless the guild switched Shared Storage off or their tier lacks it.
import { HttpError } from './app.js';
import { featureOff, featureOffError } from './features.js';
import { claimOut } from './market.js';
import { raidLevel } from './raidData.js';
import { STORAGE_LIMITS, STORES, STORE_BY_ID } from './storageData.js';
import { tierBlocks, tierOffError } from './tiers.js';

const GAME_ID_RE = /^[A-Z][A-Za-z0-9]*:[A-Z][A-Za-z0-9_]*$/;
const NONCE_RE = /^[A-Za-z0-9]{8,40}$/;
const bad = (code, message) => new HttpError(400, code, message);
const conflict = (code, message) => new HttpError(409, code, message);
const isInt = (v, min, max) => Number.isSafeInteger(v) && v >= min && v <= max;
const ms = (d) => (d instanceof Date ? d.getTime() : null);

export function createStorage({ store, now, guildCtx, requireRank, limits = {} }) {
  const S = { ...STORAGE_LIMITS, ...limits };
  const date = () => new Date(now());

  async function memberCtx(idParam, me) {
    const ctx = await guildCtx(idParam, me);
    requireRank(ctx, 'owner', 'officer', 'member');
    return ctx;
  }
  const isOff = (ctx) => featureOff(ctx.guild, 'storage') || tierBlocks(ctx.tier, 'storage');
  function requireOn(ctx) {
    if (featureOff(ctx.guild, 'storage')) throw featureOffError('storage');
    if (tierBlocks(ctx.tier, 'storage')) throw tierOffError('storage');
  }

  /** The building named in the path, once the guild's level has opened it. */
  function building(ctx, id) {
    const b = STORE_BY_ID.get(id);
    if (!b) throw new HttpError(404, 'store_not_found', 'This guild has no such storage');
    const level = raidLevel(ctx.guild.raidXp).level;
    if (level < b.level) throw new HttpError(403, 'store_locked', `The ${b.name} opens at guild level ${b.level}. This guild is level ${level}.`);
    return b;
  }

  /** `{item, qty}` or `{gold}` from a request, as `{item, qty}` with item null for gold. */
  function amount(b, body) {
    if (typeof body.nonce !== 'string' || !NONCE_RE.test(body.nonce)) throw bad('invalid_storage', 'nonce must be 8 to 40 letters or digits');
    if (body.gold !== undefined) {
      if (!b.gold) throw bad('no_gold_here', `Gold is kept in the Treasury, not the ${b.name}`);
      if (body.item !== undefined) throw bad('invalid_storage', 'Send an item or gold, not both');
      if (!isInt(body.gold, 1, S.maxGold)) throw bad('invalid_storage', `gold must be a whole number from 1 to ${S.maxGold}`);
      return { item: null, qty: body.gold };
    }
    if (typeof body.item !== 'string' || body.item.length > 80 || !GAME_ID_RE.test(body.item)) {
      throw bad('invalid_storage', 'item must be a game id like "Namespace:LocalId"');
    }
    if (!isInt(body.qty, 1, S.maxQty)) throw bad('invalid_storage', `qty must be a whole number from 1 to ${S.maxQty}`);
    return { item: body.item, qty: body.qty };
  }

  const logRow = (ctx, b, player, a, take) => ({
    guildId: ctx.gid, store: b.id, playerId: player._id, name: player.name, take,
    item: a.item ?? '', qty: a.item ? a.qty : 0, gold: a.item ? 0 : a.qty, at: date(),
  });

  const h = {
    async view({ me, params }) {
      const ctx = await memberCtx(params.id, me);
      const level = raidLevel(ctx.guild.raidXp).level;
      const rev = ctx.guild.storageRev ?? 0;
      const rules = { maxKinds: S.maxKinds, maxQty: S.maxQty, maxGold: S.maxGold };
      // Nothing to show, not an error, as with the marketplace.
      if (isOff(ctx)) return { rev, off: true, level, stores: [], log: [], rules };
      const [docs, rows] = await Promise.all([store.storageOf(ctx.gid), store.storageLog(ctx.gid, S.logEntries)]);
      const byStore = new Map(docs.map((d) => [d.store, d]));
      return {
        rev,
        level,
        stores: STORES.map((b) => {
          const unlocked = level >= b.level;
          const doc = unlocked ? byStore.get(b.id) : null;
          return {
            id: b.id, name: b.name, level: b.level, text: b.text, gold: b.gold === true, unlocked,
            items: Object.entries(doc?.items ?? {}).filter(([, qty]) => qty > 0).map(([item, qty]) => ({ item, qty })),
            goldHeld: b.gold ? doc?.gold ?? 0 : 0,
          };
        }),
        log: rows.map((r) => ({ store: r.store, playerId: r.playerId, name: r.name, take: r.take === true, item: r.item, qty: r.qty, gold: r.gold, at: ms(r.at) })),
        rules,
      };
    },

    /** The member's game has already taken this out of their bank. */
    async put({ me, player, params, body }) {
      const ctx = await memberCtx(params.id, me);
      requireOn(ctx);
      const b = building(ctx, params.store);
      const a = amount(b, body);
      const r = await store.storagePut(ctx.gid, b.id, a.item, a.qty, `${me}:${body.nonce}`, { ...S, maxQty: a.item ? S.maxQty : S.maxGold });
      if (r === 'full') {
        throw conflict('store_full', a.item
          ? `The ${b.name} has no room for that: it holds up to ${S.maxKinds} different items and ${S.maxQty} of each`
          : 'The Treasury cannot hold that much gold');
      }
      if (r === 'ok') {
        await store.insertStorageLog(logRow(ctx, b, player, a, false));
        await store.bumpStorage(ctx.gid);
      }
      return { status: r === 'ok' ? 201 : 200, body: { ok: true } };
    },

    /** Comes off the building now; the member's game receives it as a claim. */
    async take({ me, player, params, body }) {
      const ctx = await memberCtx(params.id, me);
      requireOn(ctx);
      const b = building(ctx, params.store);
      const a = amount(b, body);
      const r = await store.storageTake(ctx.gid, b.id, a.item, a.qty, `${me}:${body.nonce}`, S);
      if (r === 'short') throw conflict('not_available', a.item ? 'That many are no longer in storage' : 'There is not that much gold in the Treasury');
      // One claim per request id, so a request sent twice hands the items out once.
      const source = `take:${me}:${body.nonce}`;
      const id = await store.insertClaim({
        playerId: me, guildId: ctx.gid, kind: 'storage', item: a.item ?? '', qty: a.item ? a.qty : 0, gold: a.item ? 0 : a.qty,
        other: b.name, reason: b.id, state: 'pending', at: date(), source,
      });
      if (r === 'ok') {
        await store.insertStorageLog(logRow(ctx, b, player, a, true));
        await store.bumpStorage(ctx.gid);
      }
      const claim = id === false ? await store.claimBySource(source) : await store.getClaim(id);
      return { status: r === 'ok' ? 201 : 200, body: { claim: claim ? claimOut(claim) : null } };
    },
  };

  return {
    handlers: h,
    routes: [
      ['GET', 'guilds/:id/storage', h.view],
      ['POST', 'guilds/:id/storage/:store/put', h.put],
      ['POST', 'guilds/:id/storage/:store/take', h.take],
    ],
  };
}
