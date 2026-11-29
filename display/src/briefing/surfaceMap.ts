import { meanMotion, vesselPosition, type Vec3 } from "../lib/kepler.ts";
import type { Body, BriefingMessage, FlatSpot, LandingSite, Orbit, SiteCheck, SurfaceMarker } from "../protocol.gen.ts";

const DEG = 180 / Math.PI;

/** Where a landing points: a KSC site, or custom coordinates in degrees (east positive). */
export interface LandingPick {
  site: LandingSite;
  latitudeDeg: number | null;
  longitudeDeg: number | null;
}

/** A marker in degrees, ready to draw. */
export interface MapMarker {
  id: string;
  name: string;
  kind: SurfaceMarker["kind"];
  latitudeDeg: number;
  longitudeDeg: number;
}

/** KSC sites in degrees, the same spots the plugin's landing planner uses. */
export const SITE_DEGREES: Record<Exclude<LandingSite, "custom">, { latitudeDeg: number; longitudeDeg: number }> = {
  launchPad: { latitudeDeg: -0.09694444, longitudeDeg: -74.5575 },
  runway: { latitudeDeg: -0.0493916, longitudeDeg: -74.60864 },
};

/**
 * Position on the equirectangular body texture as fractions of its width and height: the left edge is 180 W, the
 * centre is the prime meridian, the top is the north pole. This is how the 3D map wraps the same texture on a sphere.
 */
export function toPoint(latitudeDeg: number, longitudeDeg: number): { x: number; y: number } {
  const wrapped = ((((longitudeDeg + 180) % 360) + 360) % 360) / 360;
  return { x: longitudeDeg === 180 ? 1 : wrapped, y: (90 - Math.max(-90, Math.min(90, latitudeDeg))) / 180 };
}

/** The coordinates under a point on the map, rounded to a hundredth of a degree like the typed fields. */
export function fromPoint(x: number, y: number): { latitudeDeg: number; longitudeDeg: number } {
  const round = (value: number) => Math.round(value * 100) / 100 || 0;
  const clamp = (value: number) => Math.max(0, Math.min(1, value));
  return { latitudeDeg: round(90 - clamp(y) * 180), longitudeDeg: round(clamp(x) * 360 - 180) };
}

/** The markers on one body, in degrees. */
export function markersOn(markers: readonly SurfaceMarker[], body: string): MapMarker[] {
  return markers
    .filter((marker) => marker.body === body)
    .map((marker) => ({ id: marker.id, name: marker.name, kind: marker.kind, latitudeDeg: marker.latitude * DEG, longitudeDeg: marker.longitude * DEG }));
}

/** Clicking the pad or runway marker picks that site, so the plugin lands with its own precise spot; anything else picks its coordinates. */
export function pickMarker(marker: MapMarker): LandingPick {
  if (marker.id === "site:launchPad") {
    return { site: "launchPad", latitudeDeg: null, longitudeDeg: null };
  }
  if (marker.id === "site:runway") {
    return { site: "runway", latitudeDeg: null, longitudeDeg: null };
  }
  const round = (value: number) => Math.round(value * 100) / 100 || 0;
  return { site: "custom", latitudeDeg: round(marker.latitudeDeg), longitudeDeg: round(marker.longitudeDeg) };
}

/** Where the pick lands in degrees, or null while the typed coordinates are incomplete. */
export function pickedSpot(pick: LandingPick): { latitudeDeg: number; longitudeDeg: number } | null {
  if (pick.site !== "custom") {
    return SITE_DEGREES[pick.site];
  }
  const { latitudeDeg, longitudeDeg } = pick;
  if (latitudeDeg === null || longitudeDeg === null || !Number.isFinite(latitudeDeg) || !Number.isFinite(longitudeDeg) || Math.abs(latitudeDeg) > 90 || Math.abs(longitudeDeg) > 180) {
    return null;
  }
  return { latitudeDeg, longitudeDeg };
}

/** "3.20 N 51.70 W", the way the plugin writes a landing target. */
export function formatSpot(latitudeDeg: number, longitudeDeg: number): string {
  return `${Math.abs(latitudeDeg).toFixed(2)} ${latitudeDeg < 0 ? "S" : "N"} ${Math.abs(longitudeDeg).toFixed(2)} ${longitudeDeg < 0 ? "W" : "E"}`;
}

/**
 * The site check that belongs to the current pick, or null once the pick has moved off the checked spot. The check
 * holds the radians the pick was sent as, so a tiny tolerance only absorbs the round trip.
 */
export function checkFor(pick: LandingPick, check: SiteCheck | null): SiteCheck | null {
  const spot = pick.site === "custom" ? pickedSpot(pick) : null;
  if (!check || !spot) {
    return null;
  }
  const near = (a: number, b: number) => Math.abs(a - b) < 1e-6;
  return near(spot.latitudeDeg, check.latitude * DEG) && near(spot.longitudeDeg, check.longitude * DEG) ? check : null;
}

/** True when the ground at the checked spot is steeper than FLTCOM lands on without a warning. */
export function isSteep(check: SiteCheck): boolean {
  return check.slope > check.limit;
}

/** A flat spot as a custom pick, to a ten-thousandth of a degree (under 4 m on Kerbin) so the pick stays on the flat ground. */
export function flatSpotPick(spot: FlatSpot): LandingPick {
  const round = (value: number) => Math.round(value * 10000) / 10000 || 0;
  return { site: "custom", latitudeDeg: round(spot.latitude * DEG), longitudeDeg: round(spot.longitude * DEG) };
}

/** Where and when a landing briefing touches down: at its target, when its last burn ends (the plugin ends the descent burn at the predicted touchdown). Null for every other briefing. */
export function touchdownOf(briefing: Pick<BriefingMessage, "change" | "burns">): { ut: number; latitudeDeg: number; longitudeDeg: number } | null {
  const landing = briefing.change.kind === "land" ? briefing.change.landing : null;
  const last = briefing.burns.at(-1);
  if (!landing || !last) {
    return null;
  }
  const spot = landing.site === "custom" ? { latitudeDeg: landing.latitude * DEG, longitudeDeg: landing.longitude * DEG } : SITE_DEGREES[landing.site];
  return { ut: Math.max(last.nodeUt, last.startUt + last.duration), ...spot };
}

/** "4.2°": a slope in degrees. */
export function slopeText(radians: number): string {
  return `${(radians * DEG).toFixed(1)}°`;
}

/** "640 m" or "1.4 km". */
export function distanceText(metres: number): string {
  return metres < 1000 ? `${Math.round(metres)} m` : `${(metres / 1000).toFixed(1)} km`;
}

/** "150+ M LEVEL ROUND · 36K M²": how much level ground surrounds a spot, room capped where the surface analyser stops counting. */
export function roomText(room: number, area: number): string {
  const radius = room >= 150 ? "150+ M" : `${Math.round(room)} M`;
  const size = area >= 100_000 ? `${(area / 1e6).toFixed(2)} KM²` : `${Math.round(area / 1000)}K M²`;
  return `${radius} LEVEL ROUND · ${size}`;
}

/** "750 M NE": how far and which way a flat spot lies from the checked one. */
export function flatSpotText(spot: FlatSpot): string {
  const names = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
  const turn = (((spot.bearing * DEG) % 360) + 360) % 360;
  const distance = spot.distance < 1000 ? `${Math.round(spot.distance)} M` : `${(spot.distance / 1000).toFixed(1)} KM`;
  return `${distance} ${names[Math.round(turn / 45) % 8]}`;
}

/** Where a craft passes over the ground, in map fractions: lines split where they cross the map's edge, the craft now, and where it would hit the surface. */
export interface GroundTrack {
  lines: { x: number; y: number }[][];
  now: { x: number; y: number };
  impact: { x: number; y: number } | null;
}

/** The point under an inertial position `seconds` from now, undoing the body's turn the way the 3D map's surfacePoint applies it. */
export function spotUnder(position: Vec3, body: Body, seconds: number): { latitudeDeg: number; longitudeDeg: number } {
  const r = Math.hypot(position.x, position.y, position.z);
  const turned = body.rotationAngle + (body.rotationPeriod > 0 ? (2 * Math.PI * seconds) / body.rotationPeriod : 0);
  const longitude = Math.atan2(position.y, position.x) - turned;
  const wrapped = Math.atan2(Math.sin(longitude), Math.cos(longitude));
  return { latitudeDeg: Math.asin(position.z / r) * DEG, longitudeDeg: wrapped * DEG };
}

/**
 * The next `revolutions` of an orbit over the ground of the body it circles. A hyperbolic orbit is followed until it
 * leaves the sphere of influence. The track stops at sea level, which is where `impact` is.
 */
export function groundTrack(orbit: Orbit, body: Body, revolutions = 3): GroundTrack {
  const n = meanMotion(orbit, body.gravParameter);
  const closed = orbit.eccentricity < 1;
  const seconds = closed ? (revolutions * 2 * Math.PI) / n : 4 * 3600;
  const samples = closed ? revolutions * 180 : 360;
  const edge = body.sphereOfInfluence ?? Infinity;
  const lines: { x: number; y: number }[][] = [[]];
  let impact: { x: number; y: number } | null = null;
  for (let i = 0; i <= samples; i++) {
    const t = (seconds * i) / samples;
    const position = vesselPosition({ ...orbit, meanAnomaly: orbit.meanAnomaly + n * t });
    const r = Math.hypot(position.x, position.y, position.z);
    if (r > edge) break;
    const spot = spotUnder(position, body, t);
    const point = toPoint(spot.latitudeDeg, spot.longitudeDeg);
    const line = lines[lines.length - 1]!;
    const last = line[line.length - 1];
    if (last && Math.abs(point.x - last.x) > 0.5) lines.push([point]);
    else line.push(point);
    if (r < body.radius) {
      impact = point;
      break;
    }
  }
  return { lines: lines.filter((line) => line.length > 1), now: lines[0]![0]!, impact };
}
