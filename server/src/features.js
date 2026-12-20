// The parts of the mod a guild owner can switch off for their guild.
//
// A switch key is a feature id ("market") or "feature:part" ("grounds:moat"). A guild stores only the
// keys that are off (`guilds.featuresOff`), so everything is on unless it was turned off, including
// features added later.
//
// To add a feature: add an entry here, and call `featureOff` (or `partOff`) where the server serves it.
// The mod lists whatever `catalogue()` returns, so its settings page needs no change.
import { HttpError } from './app.js';
import { TIERS } from './groundsData.js';

export const FEATURES = [
  {
    id: 'grounds',
    name: 'Guild Grounds',
    text: 'Shared tasks and the passive bonuses they give. While off, nothing is counted and no bonus applies; progress is kept.',
    partsName: 'Locations',
    parts: TIERS.flatMap((tier) => tier.locations.map((loc) => ({ id: loc.id, name: loc.name, group: tier.name }))),
  },
  {
    id: 'market',
    name: 'Marketplace',
    text: 'Members sell items to each other. Turning it off returns every listed item to its seller.',
  },
  {
    id: 'storage',
    name: 'Shared Storage',
    text: 'The Granary, Armory and Treasury: items and gold members put in for the whole guild to use. While off, nobody can put in or take out; what is stored is kept.',
  },
  {
    id: 'partyXp',
    name: 'Train together',
    text: 'Bonus XP for members doing the same action at the same time.',
  },
  {
    id: 'partyCombat',
    name: 'Fight together',
    text: 'Members fighting the same enemy add part of their damage to each other\'s fights.',
  },
  {
    id: 'raids',
    name: 'Guild Raids',
    text: 'Members fight a weekly boss together with Raid Stones. While off, nobody can raid and the Guild Tablet gives no bonus; stones are kept, and so is the guild\'s level.',
  },
];

const KEYS = new Set(FEATURES.flatMap((f) => [f.id, ...(f.parts ?? []).map((p) => `${f.id}:${p.id}`)]));

/** What the mod shows on its settings pages. */
export const catalogue = () => FEATURES.map((f) => ({
  id: f.id,
  name: f.name,
  text: f.text,
  ...(f.parts ? { partsName: f.partsName, parts: f.parts } : {}),
}));

/** The keys a guild has switched off, as stored. */
export const offKeys = (guild) => (Array.isArray(guild?.featuresOff) ? guild.featuresOff : []);

/** True when the guild has switched this whole feature off. */
export const featureOff = (guild, id) => offKeys(guild).includes(id);

/** True when the guild has switched off this part, or the whole feature it belongs to. */
export const partOff = (guild, id, part) => {
  const off = offKeys(guild);
  return off.includes(id) || off.includes(`${id}:${part}`);
};

/** The error a request gets for a feature the guild has switched off. */
export function featureOffError(id) {
  const name = FEATURES.find((f) => f.id === id)?.name ?? 'This feature';
  return new HttpError(403, 'feature_off', `The guild owner has turned ${name} off for this guild`);
}

/**
 * `{key: true|false}` from a request (true = on) as `{ on: [keys], off: [keys] }`.
 * An unknown key is an error, so an owner is never told a switch was saved when it was not.
 */
export function vFeatures(v) {
  const fail = (message) => new HttpError(400, 'invalid_feature', message);
  if (v === null || typeof v !== 'object' || Array.isArray(v)) throw fail('features must be an object of switch name to true or false');
  const entries = Object.entries(v);
  if (!entries.length || entries.length > 100) throw fail('features must name 1 to 100 switches');
  const on = [];
  const off = [];
  for (const [key, value] of entries) {
    if (!KEYS.has(key)) throw fail(`Unknown feature "${key.slice(0, 60)}"`);
    if (typeof value !== 'boolean') throw fail(`"${key}" must be true or false`);
    (value ? on : off).push(key);
  }
  return { on, off };
}
