import type { CommsNetwork, GroundStation } from "../protocol.gen.ts";

/** The game's own CommNet colours, from a weak red through yellow to a strong green. */
const WEAK = [0xff, 0x4d, 0x4d];
const FAIR = [0xff, 0xd8, 0x4a];
const STRONG = [0x5c, 0xe0, 0x8a];

/** #rrggbb for a link of this signal strength (0 to 1); out-of-range and missing values clamp. */
export function linkColor(strength: number): string {
  const s = Number.isFinite(strength) ? Math.max(0, Math.min(1, strength)) : 0;
  const [from, to, t] = s < 0.5 ? [WEAK, FAIR, s / 0.5] : [FAIR, STRONG, (s - 0.5) / 0.5];
  return `#${from.map((value, i) => Math.round(value + (to[i]! - value) * t).toString(16).padStart(2, "0")).join("")}`;
}

/** One link with both ends resolved to something drawable. */
export interface ResolvedLink<End> {
  id: string;
  strength: number;
  from: End;
  to: End;
}

/**
 * The links whose two ends can both be drawn. `vessel` resolves a vessel id and `station` a ground station; either
 * returns null for something the map does not show, and that link is left out.
 */
export function resolveLinks<End>(comms: CommsNetwork | null, vessel: (id: number) => End | null, station: (station: GroundStation) => End | null): ResolvedLink<End>[] {
  if (!comms) {
    return [];
  }
  const stations = new Map(comms.stations.map((entry) => [entry.id, entry]));
  const end = (key: string): End | null => {
    if (key.startsWith("vessel:")) {
      const id = Number(key.slice("vessel:".length));
      return Number.isInteger(id) ? vessel(id) : null;
    }
    const known = stations.get(key);
    return known ? station(known) : null;
  };
  const out: ResolvedLink<End>[] = [];
  for (const link of comms.links) {
    const from = end(link.from);
    const to = end(link.to);
    if (from !== null && to !== null) {
      out.push({ id: `${link.from}|${link.to}`, strength: link.strength, from, to });
    }
  }
  return out;
}
