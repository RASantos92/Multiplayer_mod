// Data access for guild raids. Mixed into the main store (see store.js).
//
// raidStones:   one document per Raid Stone. `ownerId` owns it; `tablet` is the guild whose Guild Tablet it
//               sits in (null while the player carries it); `l4` and `l5` are the bonuses it has earned.
// raidFights:   one document per raid: the waiting area, then the fight, then its result. `f.<playerId>` is
//               one fighter; `players` lists who is in it, for lookups.
// raidClears:   `<playerId>:<level>` with `until`: the player has cleared that level and is not rewarded
//               for it again before then (the end of the guild's week).
// raidRefusals: what the cheat limits turned down, for the admin tools.
// On the guild document: raidUnlocked, raidXp, raidEpoch (start of its first week), raidRev (moves when
// anything raid-related changes) and raidBonus ({bonusId: percent} from the stones in its tablet).
// On the player document: raidGold {v, at}, the last lifetime gold earned the server accepted.

const DAY = 24 * 60 * 60;
const isDup = (e) => e?.code === 11000;
const LIVE = { $in: ['waiting', 'fighting'] };

export function createRaidStore(db) {
  const players = db.collection('players');
  const guilds = db.collection('guilds');
  const stones = db.collection('raidStones');
  const fights = db.collection('raidFights');
  const clears = db.collection('raidClears');
  const refusals = db.collection('raidRefusals');

  return {
    raidIndexes: () => [
      stones.createIndex({ ownerId: 1 }),
      stones.createIndex({ tablet: 1 }, { partialFilterExpression: { tablet: { $type: 'objectId' } } }),
      stones.createIndex({ ownerId: 1, nonce: 1 }, { unique: true }),
      fights.createIndex({ guildId: 1, state: 1 }),
      fights.createIndex({ players: 1, state: 1 }),
      // A waiting area nobody is in any more, and a finished raid once it is old, go away by themselves.
      fights.createIndex({ expireAt: 1 }, { expireAfterSeconds: 0 }),
      clears.createIndex({ playerId: 1 }),
      clears.createIndex({ until: 1 }, { expireAfterSeconds: 30 * DAY }),
      refusals.createIndex({ playerId: 1, at: -1 }),
      refusals.createIndex({ at: 1 }, { expireAfterSeconds: 60 * DAY }),
    ],

    // ---- guild ----
    /** Marks the guild as having raids, for the first caller only. */
    unlockRaids: (guildId) => guilds.updateOne({ _id: guildId, raidUnlocked: { $ne: true } }, { $set: { raidUnlocked: true }, $inc: { raidRev: 1 } }),
    bumpRaid: (guildId) => guilds.updateOne({ _id: guildId }, { $inc: { raidRev: 1 } }),
    /** Starts the guild's first week, once. Returns the guild afterwards. */
    async startRaidEpoch(guildId, at) {
      await guilds.updateOne({ _id: guildId, raidEpoch: { $exists: false } }, { $set: { raidEpoch: at } });
      return guilds.findOne({ _id: guildId });
    },
    addRaidXp: (guildId, xp) => guilds.updateOne({ _id: guildId }, { $inc: { raidXp: xp, raidRev: 1 } }),
    setRaidBonus: (guildId, bonus) => guilds.updateOne({ _id: guildId }, { $set: { raidBonus: bonus }, $inc: { raidRev: 1 } }),

    // ---- player ----
    setRaidGold: (playerId, v, at) => players.updateOne({ _id: playerId }, { $set: { raidGold: { v, at } } }),

    // ---- stones ----
    /** Returns the new id, or false when this player already sent a stone with the same nonce. */
    async insertStone(doc) {
      try {
        return (await stones.insertOne(doc)).insertedId;
      } catch (e) {
        if (isDup(e)) return false;
        throw e;
      }
    },
    stoneByNonce: (ownerId, nonce) => stones.findOne({ ownerId, nonce }),
    getStone: (id) => stones.findOne({ _id: id }),
    stonesOf: (ownerId) => stones.find({ ownerId }).sort({ createdAt: 1 }).limit(500).toArray(),
    countStones: (ownerId) => stones.countDocuments({ ownerId }),
    /** Removes a stone its owner is carrying. False if it is in a tablet or not theirs. */
    async deleteStone(id, ownerId) {
      return (await stones.deleteOne({ _id: id, ownerId, tablet: null })).deletedCount === 1;
    },
    tabletOf: (guildId) => stones.find({ tablet: guildId }).sort({ placedAt: 1 }).limit(500).toArray(),
    countTablet: (guildId) => stones.countDocuments({ tablet: guildId }),
    /** Puts a carried stone into a guild's tablet. Returns it afterwards, or null. */
    placeStone: (id, ownerId, guildId, at) =>
      stones.findOneAndUpdate({ _id: id, ownerId, tablet: null }, { $set: { tablet: guildId, placedAt: at } }, { returnDocument: 'after' }),
    /** Takes stones out of tablets, back to their owners. Returns how many moved. */
    async unplaceStones(filter) {
      return (await stones.updateMany({ ...filter, tablet: { $ne: null } }, { $set: { tablet: null }, $unset: { placedAt: '' } })).modifiedCount;
    },
    /** Gives a stone a bonus it has not earned yet (`field` is 'l4' or 'l5'). True for the one caller that did. */
    async awardStone(id, field, value) {
      return (await stones.updateOne({ _id: id, [field]: null }, { $set: { [field]: value } })).modifiedCount === 1;
    },
    deleteStonesOf: (ownerId) => stones.deleteMany({ ownerId }),
    /** The guilds whose tablets hold a stone of this player. */
    tabletGuildsOf: (ownerId) => stones.distinct('tablet', { ownerId, tablet: { $ne: null } }),

    // ---- fights ----
    insertFight: async (doc) => (await fights.insertOne(doc)).insertedId,
    getFight: (id) => fights.findOne({ _id: id }),
    /** One conditional change to a fight. Returns it afterwards, or null when the filter no longer matched. */
    fightUpdate: (filter, update) => fights.findOneAndUpdate(filter, update, { returnDocument: 'after' }),
    deleteFight: (filter) => fights.deleteOne(filter),
    liveFightsOf(guildIds) {
      if (!guildIds.length) return Promise.resolve([]);
      return fights.find({ guildId: { $in: guildIds }, state: LIVE }).sort({ createdAt: 1 }).limit(200).toArray();
    },
    liveFightOfPlayer: (playerId) => fights.findOne({ players: playerId, state: LIVE }),

    // ---- clears ----
    /**
     * Records that the player cleared `level` and is not rewarded for it again before `until`.
     * True when this fight is the one that counts (also when asked again for the same fight).
     */
    async takeClear(playerId, level, until, fightId, now) {
      const _id = `${playerId}:${level}`;
      try {
        await clears.updateOne({ _id, until: { $lte: now } }, { $set: { playerId, level, until, fightId } }, { upsert: true });
        return true;
      } catch (e) {
        if (!isDup(e)) throw e;
        return String((await clears.findOne({ _id }))?.fightId) === String(fightId);
      }
    },
    /** The levels the player is not rewarded for again yet. */
    async clearedLevels(playerId, now) {
      return (await clears.find({ playerId, until: { $gt: now } }).toArray()).map((c) => c.level);
    },

    // ---- refusals ----
    insertRefusal: (doc) => refusals.insertOne(doc).catch(() => {}),
    listRefusals: (filter, limit) => refusals.find(filter).sort({ at: -1 }).limit(limit).toArray(),

    // ---- bulk removal ----
    /** The guild is going away: its tablet's stones go back to their owners and its raids end. */
    purgeRaidOfGuild: (guildId) =>
      Promise.all([
        stones.updateMany({ tablet: guildId }, { $set: { tablet: null }, $unset: { placedAt: '' } }),
        fights.deleteMany({ guildId }),
      ]),
    /** The player is leaving everything: their stones come out of every tablet (the stones are kept). */
    purgeRaidOfPlayer: (playerId) => stones.updateMany({ ownerId: playerId, tablet: { $ne: null } }, { $set: { tablet: null }, $unset: { placedAt: '' } }),
  };
}
