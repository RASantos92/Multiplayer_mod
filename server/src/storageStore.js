// Data access for Shared Storage. Mixed into the main store (see store.js).
//
// storage:    one document per guild and building: `items` is a map of game item id to quantity, `gold`
//             is the gold in it (Treasury only), `nonces` the ids of the latest requests applied to it.
//             Putting in and taking out are each ONE conditional update of that document, so two members
//             can never take the same items and a repeated request is never applied twice.
// storageLog: who put in or took out what, kept for 30 days.
//
// On the guild document: storageRev moves whenever a building's contents change (sent with /sync).

const DAY = 24 * 60 * 60;
const isDup = (e) => e?.code === 11000;

export function createStorageStore(db) {
  const guilds = db.collection('guilds');
  const storage = db.collection('storage');
  const log = db.collection('storageLog');
  const claims = db.collection('claims');

  /** Where an amount lives in the document: the gold field, or the item's entry in the map. */
  const fieldOf = (item) => (item ? `items.${item}` : 'gold');

  async function ensure(guildId, store) {
    try {
      await storage.updateOne({ guildId, store }, { $setOnInsert: { items: {}, gold: 0, nonces: [] } }, { upsert: true });
    } catch (e) {
      if (!isDup(e)) throw e; // two first uses raced; the document is there now
    }
  }

  return {
    storageIndexes: () => [
      storage.createIndex({ guildId: 1, store: 1 }, { unique: true }),
      log.createIndex({ guildId: 1, at: -1 }),
      log.createIndex({ playerId: 1 }),
      log.createIndex({ at: 1 }, { expireAfterSeconds: 30 * DAY }),
    ],

    /** Tells open Storage tabs (through /sync) that this guild's storage changed. */
    bumpStorage: (guildId) => guilds.updateOne({ _id: guildId }, { $inc: { storageRev: 1 } }),

    storageOf: (guildId) => storage.find({ guildId }).toArray(),

    /**
     * Adds `qty` of an item (or, with no item, of gold) to a building.
     * Returns 'ok', 'repeat' (this request was already applied) or 'full'.
     */
    async storagePut(guildId, store, item, qty, nonce, { maxKinds, maxQty, nonces }) {
      await ensure(guildId, store);
      const field = fieldOf(item);
      const room = { [field]: { $lte: maxQty - qty } };
      const fresh = item
        ? { [field]: { $exists: false }, $expr: { $lt: [{ $size: { $objectToArray: { $ifNull: ['$items', {}] } } }, maxKinds] } }
        : null;
      const r = await storage.updateOne(
        { guildId, store, nonces: { $ne: nonce }, ...(fresh ? { $or: [room, fresh] } : room) },
        { $inc: { [field]: qty }, $push: { nonces: { $each: [nonce], $slice: -nonces } } },
      );
      if (r.modifiedCount === 1) return 'ok';
      return (await storage.countDocuments({ guildId, store, nonces: nonce }, { limit: 1 })) > 0 ? 'repeat' : 'full';
    },

    /**
     * Takes `qty` of an item (or, with no item, of gold) out of a building if that much is there.
     * Returns 'ok', 'repeat' (this request was already applied) or 'short'.
     */
    async storageTake(guildId, store, item, qty, nonce, { nonces }) {
      const field = fieldOf(item);
      const r = await storage.updateOne(
        { guildId, store, nonces: { $ne: nonce }, [field]: { $gte: qty } },
        { $inc: { [field]: -qty }, $push: { nonces: { $each: [nonce], $slice: -nonces } } },
      );
      if (r.modifiedCount === 1) {
        // An item nobody has any of leaves the list, so it stops counting towards the building's limit.
        if (item) await storage.updateOne({ guildId, store, [field]: 0 }, { $unset: { [field]: '' } });
        return 'ok';
      }
      return (await storage.countDocuments({ guildId, store, nonces: nonce }, { limit: 1 })) > 0 ? 'repeat' : 'short';
    },

    claimBySource: (source) => claims.findOne({ source }),

    insertStorageLog: (doc) => log.insertOne(doc),
    storageLog: (guildId, limit) => log.find({ guildId }).sort({ at: -1, _id: -1 }).limit(limit).toArray(),

    purgeStorageOfGuild: (guildId) => Promise.all([storage.deleteMany({ guildId }), log.deleteMany({ guildId })]),
    purgeStorageOfPlayer: (playerId) => log.deleteMany({ playerId }),
  };
}
