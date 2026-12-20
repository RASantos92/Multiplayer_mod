// Shared Storage content: the buildings a guild unlocks as its guild level grows (see guildLevel.js). It lives on the
// server so levels and limits can be retuned without a new mod release.
//
// What belongs in which building is decided by each member's game (the server cannot see item data):
//   granary   food
//   armory    weapons, armor and other gear that can be equipped, except rings and amulets
//   treasury  rings, amulets and gold

export const STORES = [
  { id: 'granary', name: 'Granary', level: 5, text: 'Food of every kind.' },
  { id: 'armory', name: 'Armory', level: 10, text: 'Weapons and armor.' },
  { id: 'treasury', name: 'Treasury', level: 15, text: 'Rings, amulets and gold.', gold: true },
];

export const STORE_BY_ID = new Map(STORES.map((s) => [s.id, s]));

export const STORAGE_LIMITS = {
  maxKinds: 200, // different items one building holds
  maxQty: 1_000_000_000, // of one item in one building
  maxGold: 1_000_000_000_000, // in the Treasury
  logEntries: 30, // lines of "who put in / took out what" sent to the mod
  nonces: 300, // recent request ids a building remembers, so a repeated request is not applied twice
};
