/**
 * A made-up surface and the surface analyser's pick on it, shaped like the plugin's SiteSurveyor: slope is the
 * steepest ground within the touchdown footprint; ground over the limit is out; of the rest the lowest
 * distance - 2 x room (room capped at 150 m) wins, ties to the flatter, then the nearer spot. The home planet is flat
 * round its launch site; every other body rolls in hills a few hundred metres high, with level ground on their crests
 * and in their hollows.
 */
const DEG = Math.PI / 180;
export const FOOTPRINT = 20;
export const SEARCH_RADIUS = 3000;
export const CELL = 100;
export const ROOMY = 150;
export const ROOM_WORTH = 2;
export const SAFE_SLOPE = 5 * DEG;
const HILL = 300;
const WAVE = 800;

const local = (body, latitude, longitude) => ({ east: longitude * body.radius * Math.cos(latitude), north: latitude * body.radius });

/** Ground slope at a point, radians: the hills' gradient, none on the home planet. */
function pointSlope(body, east, north) {
  if (body.name === "Kerbin") {
    return 0;
  }
  const de = (HILL / WAVE) * Math.cos(east / WAVE) * Math.sin(north / WAVE);
  const dn = (HILL / WAVE) * Math.sin(east / WAVE) * Math.cos(north / WAVE);
  return Math.atan(Math.hypot(de, dn));
}

/** Steepest ground at a spot and on a ring FOOTPRINT metres round it. */
export function spotSlope(body, latitude, longitude) {
  const { east, north } = local(body, latitude, longitude);
  let slope = pointSlope(body, east, north);
  for (let i = 0; i < 8; i++) {
    slope = Math.max(slope, pointSlope(body, east + FOOTPRINT * Math.cos((i * Math.PI) / 4), north + FOOTPRINT * Math.sin((i * Math.PI) / 4)));
  }
  return slope;
}

const f0 = (value) => String(Math.round(value));
const degrees = (radians) => `${(radians / DEG).toFixed(1)}°`;
const distance = (metres) => (metres < 1000 ? `${f0(metres)} m` : `${(metres / 1000).toFixed(1)} km`);
const area = (squareMetres) => (squareMetres >= 100_000 ? `${(squareMetres / 1e6).toFixed(2)} km²` : `${f0(squareMetres / 1000)}k m²`);
const roomText = (spot) => `level ${spot.room >= ROOMY ? `${ROOMY} m or more` : `${f0(spot.room)} m`} round, ${area(spot.area)} of level ground`;
const COMPASS = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
const compass = (bearing) => COMPASS[Math.round((((bearing / DEG) % 360) + 360) % 360 / 45) % 8];

/** Lower wins: each metre of level ground round a spot counts two metres nearer, up to 150 m of room. */
export const score = (spot) => spot.distance - ROOM_WORTH * Math.min(Math.max(0, spot.room), ROOMY);

export const rule = (limit) =>
  `ground steeper than ${degrees(limit)} is out; of the rest the nearest wins, each metre of level ground round a spot counting ${ROOM_WORTH} m nearer, up to ${ROOMY} m of room (${ROOM_WORTH * ROOMY} m)`;

/** The analyser's read of a landing target on `body`, `limit` the steepest ground the lander stands on. */
export function survey(body, latitude, longitude, limit = SAFE_SLOPE) {
  const n = SEARCH_RADIUS / CELL;
  const size = 2 * n + 1;
  const cosLat = Math.max(1e-6, Math.cos(latitude));
  const nodes = [];
  for (let j = -n; j <= n; j++) {
    for (let i = -n; i <= n; i++) {
      const inside = Math.hypot(i, j) * CELL <= SEARCH_RADIUS;
      const lat = latitude + (j * CELL) / body.radius;
      const lon = longitude + (i * CELL) / (body.radius * cosLat);
      const slope = inside ? spotSlope(body, lat, lon) : Infinity;
      nodes.push({ i, j, lat, lon, slope, level: slope <= limit, room: 0, component: -1 });
    }
  }
  const at = (i, j) => (Math.abs(i) <= n && Math.abs(j) <= n ? nodes[(j + n) * size + (i + n)] : null);
  const blocked = nodes.filter((node) => !node.level);
  const sizes = [];
  for (const node of nodes) {
    if (!node.level) {
      continue;
    }
    let nearest = (n + 1 - Math.max(Math.abs(node.i), Math.abs(node.j))) * CELL;
    for (const other of blocked) {
      nearest = Math.min(nearest, Math.hypot(other.i - node.i, other.j - node.j) * CELL);
    }
    node.room = Math.max(FOOTPRINT, nearest - CELL / 2);
    if (node.component < 0) {
      node.component = sizes.length;
      const stack = [node];
      let count = 0;
      while (stack.length > 0) {
        const next = stack.pop();
        count++;
        for (const [di, dj] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
          const near = at(next.i + di, next.j + dj);
          if (near?.level && near.component < 0) {
            near.component = node.component;
            stack.push(near);
          }
        }
      }
      sizes.push(count);
    }
  }
  const spotOf = (node) => ({
    latitude: node.lat,
    longitude: node.lon,
    slope: node.slope,
    distance: Math.hypot(node.i, node.j) * CELL,
    bearing: Math.atan2(node.i, node.j),
    room: node.room,
    area: Math.max(Math.PI * FOOTPRINT * FOOTPRINT, sizes[node.component] * CELL * CELL),
  });
  const centre = at(0, 0);
  const target = centre.level ? spotOf(centre) : { ...spotOf(centre), room: 0, area: 0 };
  const level = nodes.filter((node) => node.level).map(spotOf);
  const pick = [...level].sort((x, y) => score(x) - score(y) || x.slope - y.slope || x.distance - y.distance)[0] ?? null;
  const flatSpot = pick && pick.distance > 0 ? pick : null;
  const nearestLevel = [...level].sort((x, y) => x.distance - y.distance)[0] ?? null;
  const nearest = flatSpot && nearestLevel && nearestLevel.distance > 0 && nearestLevel.distance < flatSpot.distance ? nearestLevel : null;
  return { target, limit, flatSpot, nearest, steep: target.slope > limit };
}

/** Why the plan lands where it does, in the plugin's words. */
export function reason(result, aimed) {
  const { target, limit, flatSpot, nearest, steep } = result;
  const head = steep
    ? `target slopes ${degrees(target.slope)}, over the ${degrees(limit)} this lander stands on`
    : `target is level (${degrees(target.slope)}, limit ${degrees(limit)}), ${roomText(target)}`;
  if (!flatSpot) {
    return steep ? `${head}; nothing level within ${SEARCH_RADIUS / 1000} km` : `${head}; landing on the target`;
  }
  let text = `${head}${aimed ? "; aiming at level ground " : "; better level ground "}${distance(flatSpot.distance)} ${compass(flatSpot.bearing)} (${degrees(flatSpot.slope)}, ${roomText(flatSpot)})`;
  if (nearest) {
    text += `; nearer level ground ${distance(nearest.distance)} ${compass(nearest.bearing)} has only ${f0(nearest.room)} m of room`;
  } else if (!steep) {
    text += `; the target has only ${f0(target.room)} m of room`;
  }
  return text + (aimed ? "" : "; landing on the exact spot as asked");
}

/** The amber briefing lines: a move off the target, or a steep target the plan still lands on. */
export function warnings(result, vesselId, aimed) {
  const { target, limit, flatSpot, steep } = result;
  if (aimed && flatSpot) {
    return [{ severity: "amber", vesselId, text: `landing moved: ${reason(result, true)}` }];
  }
  if (!steep) {
    return [];
  }
  const tail = flatSpot
    ? `level ground (${degrees(flatSpot.slope)}) ${distance(flatSpot.distance)} ${compass(flatSpot.bearing)}: use flat spot`
    : `nothing flatter than ${degrees(limit)} within ${SEARCH_RADIUS / 1000} km`;
  return [{ severity: "amber", vesselId, text: `landing site slopes ${degrees(target.slope)} (over ${degrees(limit)}): the lander may tip or slide; ${tail}` }];
}

/** The SiteCheck a landing briefing carries. */
export function siteCheck(result, aimed) {
  const { target, limit, flatSpot } = result;
  const moved = aimed && flatSpot !== null;
  return {
    latitude: target.latitude,
    longitude: target.longitude,
    slope: target.slope,
    limit,
    footprint: FOOTPRINT,
    searchRadius: SEARCH_RADIUS,
    room: target.room,
    area: target.area,
    flatSpot: flatSpot && { latitude: flatSpot.latitude, longitude: flatSpot.longitude, slope: flatSpot.slope, distance: flatSpot.distance, bearing: flatSpot.bearing, room: flatSpot.room, area: flatSpot.area },
    aimedAtFlatSpot: moved,
    reason: reason(result, moved),
    rule: rule(limit),
  };
}
