import { advance, meanMotion, vesselPosition, type Vec3 } from "../lib/kepler.ts";
import type { Body } from "../protocol.gen.ts";
import { fromPoint, spotUnder, toPoint } from "./surfaceMap.ts";

/**
 * Where the sun stands over a body, from the fleet snapshot alone. Conventions, the same as the ground track and the 3D
 * map: positions are in the orbit frame (z toward the north pole), a body's longitude 0 points rotationAngle from x,
 * and longitudes are east positive in (-180, 180]. A spot is in daylight while the centre of the sun is above its
 * horizon on a smooth sphere: terrain, the sun's width and any atmosphere are left out.
 */

const DEG = 180 / Math.PI;
const ORIGIN: Vec3 = { x: 0, y: 0, z: 0 };

export interface Spot {
  latitudeDeg: number;
  longitudeDeg: number;
}

export interface MapPoint {
  x: number;
  y: number;
}

export interface Rect {
  x0: number;
  y0: number;
  x1: number;
  y1: number;
}

/** A body's position from the star `dt` seconds after the snapshot: its orbit plus each parent's, up the chain. Null for an unknown body. */
export function heliocentric(bodies: readonly Body[], name: string, dt = 0): Vec3 | null {
  const byName = new Map(bodies.map((body) => [body.name, body]));
  let body = byName.get(name);
  if (!body) {
    return null;
  }
  let position = ORIGIN;
  while (body?.orbit) {
    const parent = byName.get(body.orbit.referenceBody);
    const at = vesselPosition(advance(body.orbit, parent?.gravParameter ?? 0, dt));
    position = { x: position.x + at.x, y: position.y + at.y, z: position.z + at.z };
    body = parent;
  }
  return position;
}

/** The point on a body with the sun straight overhead, `dt` seconds after the snapshot. Null for the star, which has no night, and for an unknown body. */
export function subsolarPoint(bodies: readonly Body[], name: string, dt = 0): Spot | null {
  const body = bodies.find((candidate) => candidate.name === name);
  const position = body?.orbit ? heliocentric(bodies, name, dt) : null;
  if (!body || !position || Math.hypot(position.x, position.y, position.z) === 0) {
    return null;
  }
  return spotUnder({ x: -position.x, y: -position.y, z: -position.z }, body, dt);
}

/** The sun's height above the horizon at a spot, in degrees: 90 under the subsolar point, negative at night. */
export function sunElevation(sun: Spot, spot: Spot): number {
  const a = sun.latitudeDeg / DEG;
  const b = spot.latitudeDeg / DEG;
  const sine = Math.sin(a) * Math.sin(b) + Math.cos(a) * Math.cos(b) * Math.cos((spot.longitudeDeg - sun.longitudeDeg) / DEG);
  return Math.asin(Math.max(-1, Math.min(1, sine))) * DEG;
}

/**
 * The night side on the equirectangular map between map fractions `from` and `to`: `edge` is the terminator from
 * west to east, `area` closes it over the pole that is dark (the south pole while the sun is north of the equator).
 */
export function nightOutline(sun: Spot, from = 0, to = 1, samples = 361): { edge: MapPoint[]; area: MapPoint[] } {
  const a = sun.latitudeDeg / DEG;
  // At an equinox the terminator is two meridians; the tiny tilt keeps the formula finite and draws them nearly upright.
  const tangent = Math.tan(a) || 1e-12;
  const edge: MapPoint[] = [];
  for (let i = 0; i < samples; i++) {
    const x = from + ((to - from) * i) / (samples - 1);
    const latitude = Math.atan(-Math.cos((x * 360 - 180 - sun.longitudeDeg) / DEG) / tangent) * DEG;
    edge.push({ x, y: (90 - latitude) / 180 });
  }
  const pole = tangent > 0 ? 1 : 0;
  return { edge, area: [...edge, { x: to, y: pole }, { x: from, y: pole }] };
}

/** How far below the horizon the moon icon's spot must be, so it sits inside the night and off the terminator. */
const MOON_DEPTH = 6;
const MOON_GRID = 48;

/**
 * Where the moon icon sits: the darkest spot of `area` (map fractions) that `place` puts inside `bounds` and at least
 * `gap` from every point of `avoid`. `place`, `bounds`, `avoid` and `gap` share the caller's units, such as screen
 * pixels. The antisolar point wins whenever it is clear. Null when no clear night shows.
 */
export function moonSpot(sun: Spot, area: Rect, place: (point: MapPoint) => MapPoint, bounds: Rect, avoid: readonly MapPoint[], gap: number): MapPoint | null {
  const candidates = [toPoint(-sun.latitudeDeg, sun.longitudeDeg > 0 ? sun.longitudeDeg - 180 : sun.longitudeDeg + 180)];
  for (let i = 0; i <= MOON_GRID; i++) {
    for (let j = 0; j <= MOON_GRID / 2; j++) {
      candidates.push({ x: area.x0 + ((area.x1 - area.x0) * i) / MOON_GRID, y: area.y0 + ((area.y1 - area.y0) * j) / (MOON_GRID / 2) });
    }
  }
  let best: MapPoint | null = null;
  let darkest = -MOON_DEPTH;
  for (const point of candidates) {
    const at = place(point);
    if (at.x < bounds.x0 || at.x > bounds.x1 || at.y < bounds.y0 || at.y > bounds.y1 || avoid.some((other) => Math.hypot(other.x - at.x, other.y - at.y) < gap)) {
      continue;
    }
    const elevation = sunElevation(sun, fromPoint(point.x, point.y));
    if (elevation < darkest) {
      darkest = elevation;
      best = point;
    }
  }
  return best;
}

/** Day or night at a spot, and the seconds until the sun next sets or rises there; `change` is null when that is more than a solar day away. */
export interface Daylight {
  day: boolean;
  change: number | null;
}

const SCAN_STEPS = 240;

/** The light at a spot on a body `dt` seconds after the snapshot. Null for the star and for an unknown body. */
export function daylightAt(bodies: readonly Body[], name: string, spot: Spot, dt: number): Daylight | null {
  const elevation = (t: number) => {
    const sun = subsolarPoint(bodies, name, t);
    return sun ? sunElevation(sun, spot) : null;
  };
  const start = elevation(dt);
  if (start === null) {
    return null;
  }
  const day = start > 0;
  const span = solarDay(bodies, name);
  if (!Number.isFinite(span)) {
    return { day, change: null };
  }
  const step = (1.05 * span) / SCAN_STEPS;
  let before = dt;
  for (let i = 1; i <= SCAN_STEPS; i++) {
    const after = dt + step * i;
    if (elevation(after)! > 0 !== day) {
      let low = before;
      let high = after;
      for (let k = 0; k < 40; k++) {
        const middle = (low + high) / 2;
        if (elevation(middle)! > 0 === day) {
          low = middle;
        } else {
          high = middle;
        }
      }
      return { day, change: high - dt };
    }
    before = after;
  }
  return { day, change: null };
}

/** Seconds from one noon to the next: the turn of the body against the yearly drift of the sun, the year being that of the planet the body belongs to. */
function solarDay(bodies: readonly Body[], name: string): number {
  const byName = new Map(bodies.map((body) => [body.name, body]));
  const body = byName.get(name)!;
  let planet = body;
  while (planet.orbit && byName.get(planet.orbit.referenceBody)?.orbit) {
    planet = byName.get(planet.orbit.referenceBody)!;
  }
  const star = planet.orbit ? byName.get(planet.orbit.referenceBody) : undefined;
  const year = planet.orbit && star ? (2 * Math.PI) / meanMotion(planet.orbit, star.gravParameter) : Infinity;
  const turn = body.rotationPeriod > 0 ? 1 / body.rotationPeriod : 0;
  return 1 / Math.abs(turn - 1 / year);
}

/** A crescent in a 12 by 12 box, lit side to the right: the night marker on both surface maps. */
export const MOON_PATH = "M7.71 1.3 A5 5 0 1 0 9.83 9.21 A4.2 4.2 0 0 1 7.71 1.3 Z";
