/**
 * Stands in for the plugin's surface map answers: relief tiles from a made-up terrain, and a SCANsat coverage map
 * that has Kerbin fully mapped, the Mun partly mapped by a polar scanner, and nothing else.
 */

const DEG = Math.PI / 180;
export const TILE_SIZE = 64;
export const MAX_LEVEL = 7;
const OCEAN_WORLDS = new Set(["Kerbin", "Eve", "Laythe"]);

const seedOf = (name) => [...name].reduce((hash, char) => (hash * 31 + char.charCodeAt(0)) >>> 0, 7);

function random(seed) {
  return () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const shapes = new Map();

/** Octaves of sines on the unit sphere, so there is no seam at 180 degrees, plus a few round craters. */
function shapeOf(body) {
  if (!shapes.has(body)) {
    const next = random(seedOf(body));
    const octaves = Array.from({ length: 9 }, (_, k) => ({ frequency: 1.7 * 2 ** k, weight: 0.55 ** k, phase: [next() * 6.28, next() * 6.28, next() * 6.28] }));
    const craters = Array.from({ length: OCEAN_WORLDS.has(body) ? 0 : 40 }, () => {
      const lat = Math.asin(next() * 2 - 1);
      const lon = next() * 2 * Math.PI;
      return { x: Math.cos(lat) * Math.cos(lon), y: Math.cos(lat) * Math.sin(lon), z: Math.sin(lat), radius: 0.02 + next() * 0.12 };
    });
    shapes.set(body, { octaves, craters });
  }
  return shapes.get(body);
}

/** Altitude above sea level in meters; ocean worlds dip below 0. */
export function terrainAltitude(body, highest, latitudeDeg, longitudeDeg) {
  const lat = latitudeDeg * DEG;
  const lon = longitudeDeg * DEG;
  const x = Math.cos(lat) * Math.cos(lon);
  const y = Math.cos(lat) * Math.sin(lon);
  const z = Math.sin(lat);
  const { octaves, craters } = shapeOf(body);
  let h = 0;
  for (const { frequency, weight, phase } of octaves) {
    h += weight * Math.sin(frequency * x + phase[0]) * Math.cos(frequency * y + phase[1]) * Math.sin(frequency * z + phase[2]);
  }
  for (const crater of craters) {
    const d = Math.acos(Math.max(-1, Math.min(1, x * crater.x + y * crater.y + z * crater.z))) / crater.radius;
    if (d < 1.3) {
      h += d < 1 ? -0.6 * (1 - d * d) : 0.25 * Math.sin(((d - 1) / 0.3) * Math.PI);
    }
  }
  const top = highest > 0 ? highest : 3000;
  return OCEAN_WORLDS.has(body) ? h * top * 0.6 : (0.45 + 0.4 * h) * top;
}

export const validTile = (level, x, y) => level <= MAX_LEVEL && x < 2 ** (level + 1) && y < 2 ** level;

/** One relief message, sampled at cell centres the way ReliefGrid does. */
export function reliefMessage(body, highest, level, x, y) {
  const heights = new Float64Array(TILE_SIZE * TILE_SIZE);
  const columns = 2 ** (level + 1);
  const rows = 2 ** level;
  for (let row = 0; row < TILE_SIZE; row++) {
    for (let column = 0; column < TILE_SIZE; column++) {
      const lon = -180 + ((x + (column + 0.5) / TILE_SIZE) * 360) / columns;
      const lat = 90 - ((y + (row + 0.5) / TILE_SIZE) * 180) / rows;
      heights[row * TILE_SIZE + column] = terrainAltitude(body, highest, lat, lon);
    }
  }
  let min = Infinity;
  let max = -Infinity;
  for (const h of heights) {
    min = Math.min(min, h);
    max = Math.max(max, h);
  }
  const bytes = Buffer.alloc(heights.length * 2);
  heights.forEach((h, i) => bytes.writeUInt16LE(max > min ? Math.round(((h - min) / (max - min)) * 65535) : 0, i * 2));
  return { type: "relief", body, level, x, y, width: TILE_SIZE, height: TILE_SIZE, minAltitude: min, maxAltitude: max, heights: bytes.toString("base64") };
}

/** Whether the made-up scanners have mapped a degree cell. */
export function mapped(body, latitudeDeg, longitudeDeg) {
  if (body === "Kerbin") {
    return true;
  }
  if (body !== "Mun") {
    return false;
  }
  // The landing area, then the swaths of a polar scanner a few orbits in.
  if (latitudeDeg > -12 && latitudeDeg < 18 && longitudeDeg > -85 && longitudeDeg < -20) {
    return true;
  }
  if (Math.abs(latitudeDeg) > 78) {
    return true;
  }
  for (let pass = 0; pass < 9; pass++) {
    const track = -170 + pass * 38 + latitudeDeg * 0.3;
    if (Math.abs(((longitudeDeg - track + 540) % 360) - 180) < 7) {
      return true;
    }
  }
  return false;
}

/** The coverage message: one bit per degree cell, row by row from the north pole, low bit first. */
export function coverageMessage(body) {
  const cells = Buffer.alloc((360 * 180) / 8);
  let count = 0;
  for (let row = 0; row < 180; row++) {
    for (let column = 0; column < 360; column++) {
      if (mapped(body, 89.5 - row, -179.5 + column)) {
        const i = row * 360 + column;
        cells[i >> 3] |= 1 << (i & 7);
        count++;
      }
    }
  }
  return { type: "scanCoverage", body, width: 360, height: 180, fraction: count / (360 * 180), cells: cells.toString("base64") };
}
