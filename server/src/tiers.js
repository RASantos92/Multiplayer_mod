// Custom tiers: up to MAX_TIERS named groups a guild's owner and officers make for its members, each with
// its own list of guild features it may not use.
//
// A guild stores its tiers as `guilds.tiers`: [{ id, name, nameLower, off: [feature ids] }]. A member is in
// a tier when `members.tier` holds its id; owners and officers are never in one. As with the guild's own
// switches (features.js) only what is off is stored, so a feature added later starts on for every tier.
//
// A feature runs for a member when the guild has it on AND their tier allows it. /me and /sync send a
// member the two lists merged, so a game from before tiers already treats a feature its tier lacks as off.
import { randomBytes } from 'node:crypto';
import { HttpError } from './app.js';
import { FEATURES, offKeys } from './features.js';

export const MAX_TIERS = 3;

const FEATURE_IDS = new Set(FEATURES.map((f) => f.id));
const RESERVED = new Set(['owner', 'officer', 'member']);
const fail = (message) => new HttpError(400, 'invalid_tier', message);

export const newTierId = () => randomBytes(4).toString('hex');
export const isTierId = (v) => typeof v === 'string' && /^[0-9a-f]{8}$/.test(v);

/** A guild's tiers, as stored. */
export const tiersOf = (guild) => (Array.isArray(guild?.tiers) ? guild.tiers : []);

export const tierOut = (t) => ({ id: t.id, name: t.name, off: Array.isArray(t.off) ? t.off : [] });

/** The tier a membership row is in, or null. A tier that was deleted, or set on the owner or an officer, counts as none. */
export function tierOf(guild, member) {
  if (!member?.tier || member.rank !== 'member' || guild.ownerId === member.playerId) return null;
  return tiersOf(guild).find((t) => t.id === member.tier) ?? null;
}

/** True when this tier (or null for none) may not use the feature. */
export const tierBlocks = (tier, feature) => Boolean(tier?.off?.includes(feature));

/** Everything that is off for this member: the guild's switches plus what their tier lacks. */
export function memberOff(guild, member) {
  const tier = tierOf(guild, member);
  return tier?.off?.length ? [...new Set([...offKeys(guild), ...tier.off])] : offKeys(guild);
}

/** The error a request gets for a feature the caller's tier does not include. */
export function tierOffError(feature) {
  const name = FEATURES.find((f) => f.id === feature)?.name ?? 'this feature';
  return new HttpError(403, 'tier_off', `Your tier in this guild does not include ${name}`);
}

export function vTierName(v) {
  if (typeof v !== 'string') throw fail('name must be a string');
  const s = v.trim().replace(/ {2,}/g, ' ');
  if (!/^[A-Za-z0-9 _-]{2,16}$/.test(s)) throw fail('Tier name must be 2 to 16 characters: letters, digits, spaces, - and _');
  if (RESERVED.has(s.toLowerCase())) throw fail('Owner, Officer and Member are already taken');
  return s;
}

/**
 * `{feature: true|false}` from a request (true = the tier may use it), applied to the tier's current
 * list of features that are off. Returns the new list.
 */
export function vTierFeatures(v, current = []) {
  if (v === null || typeof v !== 'object' || Array.isArray(v)) throw fail('features must be an object of feature id to true or false');
  const entries = Object.entries(v);
  if (!entries.length || entries.length > 20) throw fail('features must name 1 to 20 features');
  const off = new Set(current.filter((id) => FEATURE_IDS.has(id)));
  for (const [key, value] of entries) {
    if (!FEATURE_IDS.has(key)) throw fail(`Unknown feature "${key.slice(0, 60)}"`);
    if (typeof value !== 'boolean') throw fail(`"${key}" must be true or false`);
    if (value) off.delete(key);
    else off.add(key);
  }
  return [...off];
}
