import { toPoint } from "../briefing/surfaceMap.ts";
import type { ReliefTile, ReliefTileKey, ScanCoverage, Vessel } from "../protocol.gen.ts";

/**
 * The zoomable surface map's maths. The map is the body's equirectangular projection in fractions: x 0 is 180 W and
 * 1 is 180 E, y 0 is the north pole and 1 the south pole, the same as the body texture and the briefing's surface map.
 */

export const MAX_ZOOM = 64;
/** Relief tiles are this many samples a side, and the plugin keeps levels 0 to MAX_LEVEL (ReliefGrid on its side). */
export const TILE_SIZE = 64;
export const MAX_LEVEL = 7;
/** The plugin answers at most this many tiles per request. */
export const REQUEST_LIMIT = 96;
/** The whole body at this level is the backdrop: 32 tiles, 512 by 256 samples. */
export const BASE_LEVEL = 2;
/** A detail tile should cover at least this many screen pixels across, so a request stays under the limit. */
const MIN_TILE_PX = 160;
const DEG = 180 / Math.PI;

export interface Size {
  width: number;
  height: number;
}

/** zoom 1 shows the whole map; cx, cy are the map fractions at the middle of the view. */
export interface SurfaceViewState {
  zoom: number;
  cx: number;
  cy: number;
}

export interface MapPoint {
  x: number;
  y: number;
}

export const HOME_VIEW: SurfaceViewState = { zoom: 1, cx: 0.5, cy: 0.5 };

/** Pixel width of the whole map at this zoom: at zoom 1 the 2:1 map just fits the view. */
export function mapWidth(view: SurfaceViewState, size: Size): number {
  return Math.max(1, Math.min(size.width, 2 * size.height)) * view.zoom;
}

/** Keeps the zoom in range and the map covering the view; an axis smaller than the view stays centred. */
export function clampView(view: SurfaceViewState, size: Size): SurfaceViewState {
  const zoom = Math.max(1, Math.min(MAX_ZOOM, Number.isFinite(view.zoom) ? view.zoom : 1));
  const w = mapWidth({ ...view, zoom }, size);
  const axis = (centre: number, mapPx: number, viewPx: number) => {
    if (mapPx <= viewPx) {
      return 0.5;
    }
    const half = viewPx / 2 / mapPx;
    return Math.max(half, Math.min(1 - half, Number.isFinite(centre) ? centre : 0.5));
  };
  return { zoom, cx: axis(view.cx, w, size.width), cy: axis(view.cy, w / 2, size.height) };
}

export function toScreen(view: SurfaceViewState, size: Size, point: MapPoint): MapPoint {
  const w = mapWidth(view, size);
  return { x: size.width / 2 + (point.x - view.cx) * w, y: size.height / 2 + (point.y - view.cy) * (w / 2) };
}

export function fromScreen(view: SurfaceViewState, size: Size, screen: MapPoint): MapPoint {
  const w = mapWidth(view, size);
  return { x: view.cx + (screen.x - size.width / 2) / w, y: view.cy + (screen.y - size.height / 2) / (w / 2) };
}

/** Zooms by `factor` keeping the map point under the screen point `at` where it is (the wheel and pinch zoom). */
export function zoomAt(view: SurfaceViewState, size: Size, factor: number, at: MapPoint): SurfaceViewState {
  const under = fromScreen(view, size, at);
  const zoom = Math.max(1, Math.min(MAX_ZOOM, view.zoom * factor));
  const w = mapWidth({ ...view, zoom }, size);
  return clampView({ zoom, cx: under.x - (at.x - size.width / 2) / w, cy: under.y - (at.y - size.height / 2) / (w / 2) }, size);
}

/** Drags the map by screen pixels. */
export function panBy(view: SurfaceViewState, size: Size, dx: number, dy: number): SurfaceViewState {
  const w = mapWidth(view, size);
  return clampView({ ...view, cx: view.cx - dx / w, cy: view.cy - dy / (w / 2) }, size);
}

/** Centres a map point at the given zoom. */
export function centreOn(point: MapPoint, zoom: number, size: Size): SurfaceViewState {
  return clampView({ zoom, cx: point.x, cy: point.y }, size);
}

/** The part of the map in view, in fractions, clipped to the map. */
export function visibleRect(view: SurfaceViewState, size: Size): { x0: number; y0: number; x1: number; y1: number } {
  const a = fromScreen(view, size, { x: 0, y: 0 });
  const b = fromScreen(view, size, { x: size.width, y: size.height });
  const clip = (value: number) => Math.max(0, Math.min(1, value));
  return { x0: clip(a.x), y0: clip(a.y), x1: clip(b.x), y1: clip(b.y) };
}

/** The finest relief level whose tiles still cover MIN_TILE_PX on screen; never coarser than the backdrop. */
export function detailLevel(view: SurfaceViewState, size: Size): number {
  const columns = mapWidth(view, size) / MIN_TILE_PX;
  return Math.max(BASE_LEVEL, Math.min(MAX_LEVEL, Math.floor(Math.log2(Math.max(1, columns))) - 1));
}

export const columnsAt = (level: number) => 2 ** (level + 1);
export const rowsAt = (level: number) => 2 ** level;

/** The tiles of one level that touch a rectangle of the map, nearest the middle first. */
export function tilesIn(level: number, rect: { x0: number; y0: number; x1: number; y1: number }): ReliefTileKey[] {
  const columns = columnsAt(level);
  const rows = rowsAt(level);
  const first = (value: number, count: number) => Math.max(0, Math.min(count - 1, Math.floor(value * count)));
  const last = (value: number, count: number) => Math.max(0, Math.min(count - 1, Math.ceil(value * count) - 1));
  const keys: ReliefTileKey[] = [];
  for (let y = first(rect.y0, rows); y <= last(rect.y1, rows); y++) {
    for (let x = first(rect.x0, columns); x <= last(rect.x1, columns); x++) {
      keys.push({ level, x, y });
    }
  }
  const mx = ((rect.x0 + rect.x1) / 2) * columns - 0.5;
  const my = ((rect.y0 + rect.y1) / 2) * rows - 0.5;
  return keys.sort((a, b) => Math.hypot(a.x - mx, a.y - my) - Math.hypot(b.x - mx, b.y - my));
}

/** What to ask the plugin for: the detail tiles in view first, then the backdrop, at most REQUEST_LIMIT. */
export function tilesToRequest(view: SurfaceViewState, size: Size): ReliefTileKey[] {
  const rect = visibleRect(view, size);
  const level = detailLevel(view, size);
  const detail = level > BASE_LEVEL ? tilesIn(level, rect) : [];
  const base = tilesIn(BASE_LEVEL, { x0: 0, y0: 0, x1: 1, y1: 1 });
  return [...detail, ...base].slice(0, REQUEST_LIMIT);
}

export const tileKey = (body: string, level: number, x: number, y: number) => `${body}/${level}/${x}/${y}`;

/** A relief tile decoded to metres, row by row from its north-west corner. */
export interface DecodedTile {
  body: string;
  level: number;
  x: number;
  y: number;
  width: number;
  height: number;
  heights: Float32Array;
}

function bytesOf(base64: string): Uint8Array {
  const text = atob(base64);
  const bytes = new Uint8Array(text.length);
  for (let i = 0; i < text.length; i++) {
    bytes[i] = text.charCodeAt(i);
  }
  return bytes;
}

/** Undoes the plugin's quantization: each little-endian uint16 is a step between the tile's lowest and highest sample. Null when the sizes disagree. */
export function decodeTile(tile: ReliefTile): DecodedTile | null {
  const bytes = bytesOf(tile.heights);
  const count = tile.width * tile.height;
  if (count === 0 || bytes.length !== count * 2) {
    return null;
  }
  const span = tile.maxAltitude - tile.minAltitude;
  const heights = new Float32Array(count);
  for (let i = 0; i < count; i++) {
    heights[i] = tile.minAltitude + ((bytes[2 * i]! | (bytes[2 * i + 1]! << 8)) / 65535) * span;
  }
  return { body: tile.body, level: tile.level, x: tile.x, y: tile.y, width: tile.width, height: tile.height, heights };
}

/** SCANsat altimetry coverage, one bit per cell. */
export interface Coverage {
  width: number;
  height: number;
  fraction: number;
  bits: Uint8Array;
}

export function decodeCoverage(message: ScanCoverage): Coverage | null {
  const bits = bytesOf(message.cells);
  return message.width > 0 && message.height > 0 && bits.length * 8 >= message.width * message.height ? { width: message.width, height: message.height, fraction: message.fraction, bits } : null;
}

/** Whether the cell under a map point is mapped. */
export function covered(coverage: Coverage, point: MapPoint): boolean {
  const column = Math.max(0, Math.min(coverage.width - 1, Math.floor(point.x * coverage.width)));
  const row = Math.max(0, Math.min(coverage.height - 1, Math.floor(point.y * coverage.height)));
  const i = row * coverage.width + column;
  return ((coverage.bits[i >> 3]! >> (i & 7)) & 1) === 1;
}

/** Relief tiles and SCANsat coverage the plugin sent, the oldest dropped first past `limit`. `version` changes with every arrival. */
export class SurfaceStore {
  version = 0;
  private readonly tiles = new Map<string, DecodedTile>();
  private readonly coverage = new Map<string, Coverage>();

  private readonly limit: number;

  constructor(limit = 600) {
    this.limit = limit;
  }

  add(message: ReliefTile | ScanCoverage): void {
    if (message.type === "scanCoverage") {
      const decoded = decodeCoverage(message);
      if (decoded) {
        this.coverage.set(message.body, decoded);
        this.version++;
      }
      return;
    }
    const decoded = decodeTile(message);
    if (!decoded) {
      return;
    }
    const key = tileKey(message.body, message.level, message.x, message.y);
    this.tiles.delete(key);
    this.tiles.set(key, decoded);
    while (this.tiles.size > this.limit) {
      this.tiles.delete(this.tiles.keys().next().value!);
    }
    this.version++;
  }

  tile(body: string, level: number, x: number, y: number): DecodedTile | undefined {
    return this.tiles.get(tileKey(body, level, x, y));
  }

  coverageOf(body: string): Coverage | undefined {
    return this.coverage.get(body);
  }

  /** The finest tile that holds a map point, at `level` or coarser. */
  finestAt(body: string, point: MapPoint, level = MAX_LEVEL): DecodedTile | undefined {
    for (let at = level; at >= 0; at--) {
      const x = Math.min(columnsAt(at) - 1, Math.max(0, Math.floor(point.x * columnsAt(at))));
      const y = Math.min(rowsAt(at) - 1, Math.max(0, Math.floor(point.y * rowsAt(at))));
      const found = this.tile(body, at, x, y);
      if (found) {
        return found;
      }
    }
    return undefined;
  }

  /** The terrain height under a map point from the finest tile at hand, or null before any tile of that spot came. */
  altitudeAt(body: string, point: MapPoint): number | null {
    const tile = this.finestAt(body, point);
    if (!tile) {
      return null;
    }
    const column = Math.min(tile.width - 1, Math.max(0, Math.floor((point.x * columnsAt(tile.level) - tile.x) * tile.width)));
    const row = Math.min(tile.height - 1, Math.max(0, Math.floor((point.y * rowsAt(tile.level) - tile.y) * tile.height)));
    return tile.heights[row * tile.width + column]!;
  }
}

/** Where a tile sits on the map, in fractions. */
export function tileRect(level: number, x: number, y: number): { x0: number; y0: number; x1: number; y1: number } {
  const columns = columnsAt(level);
  const rows = rowsAt(level);
  return { x0: x / columns, y0: y / rows, x1: (x + 1) / columns, y1: (y + 1) / rows };
}

/** FLTCOM's own muted ramp from lowland to peaks, and a slate blue for sea floor. */
const RAMP: readonly (readonly [number, number, number])[] = [
  [52, 60, 48],
  [96, 96, 70],
  [138, 124, 96],
  [176, 166, 146],
  [226, 222, 214],
];
const BELOW = [40, 58, 78] as const;

/** `sea`: ground below sea level is under water. Airless bodies have no sea, so their low craters take the lowland colour. */
export function rampColor(altitude: number, highest: number, sea: boolean): readonly [number, number, number] {
  if (altitude < 0 && sea) {
    return BELOW;
  }
  const t = Math.max(0, Math.min(1, altitude / Math.max(1, highest))) * (RAMP.length - 1);
  const i = Math.min(RAMP.length - 2, Math.floor(t));
  const f = t - i;
  const a = RAMP[i]!;
  const b = RAMP[i + 1]!;
  return [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f, a[2] + (b[2] - a[2]) * f];
}

/**
 * RGBA pixels for a tile: height colour times a hillshade lit from the north-west. With `coverage`, cells SCANsat has
 * not mapped are left transparent so the plain map shows through.
 */
export function shadeTile(tile: DecodedTile, radius: number, highest: number, sea: boolean, coverage: Coverage | null): Uint8ClampedArray {
  const { width, height, heights } = tile;
  const pixels = new Uint8ClampedArray(width * height * 4);
  const columns = columnsAt(tile.level);
  const rows = rowsAt(tile.level);
  const northSouth = (Math.PI * radius) / (rows * height);
  const light = { x: -0.5, y: 0.5, z: 0.7071 };
  const at = (column: number, row: number) => heights[Math.max(0, Math.min(height - 1, row)) * width + Math.max(0, Math.min(width - 1, column))]!;
  for (let row = 0; row < height; row++) {
    const mapY = (tile.y + (row + 0.5) / height) / rows;
    const latitude = (0.5 - mapY) * Math.PI;
    const eastWest = Math.max(1, (2 * Math.PI * radius * Math.cos(latitude)) / (columns * width));
    for (let column = 0; column < width; column++) {
      const i = row * width + column;
      if (coverage && !covered(coverage, { x: (tile.x + (column + 0.5) / width) / columns, y: mapY })) {
        continue;
      }
      const east = (at(column + 1, row) - at(column - 1, row)) / (2 * eastWest);
      const north = (at(column, row - 1) - at(column, row + 1)) / (2 * northSouth);
      const length = Math.hypot(east, north, 1);
      const lit = Math.max(0, (-east * light.x - north * light.y + light.z) / length);
      const shade = 0.35 + 0.8 * lit;
      const [r, g, b] = rampColor(heights[i]!, highest, sea);
      pixels[4 * i] = r * shade;
      pixels[4 * i + 1] = g * shade;
      pixels[4 * i + 2] = b * shade;
      pixels[4 * i + 3] = 255;
    }
  }
  return pixels;
}


/** The craft landed or splashed on a body, where they sit on its map. */
export function landedOn(vessels: readonly Vessel[], body: string): { vessel: Vessel; point: MapPoint }[] {
  return vessels.flatMap((vessel) => {
    const location = vessel.location;
    return location.kind === "surface" && location.body === body ? [{ vessel, point: toPoint(location.latitude * DEG, location.longitude * DEG) }] : [];
  });
}

/** Screen pixels a marker's name takes: names further apart than this never overlap. */
const LABEL_WIDTH = 110;
const LABEL_HEIGHT = 12;

/** Which markers show their name: the selected one first, then in order each whose name would not cover one already shown. */
export function labelled(markers: readonly { id: string; at: MapPoint }[], selected: string | null): Set<string> {
  const order = [...markers].sort((a, b) => Number(b.id === selected) - Number(a.id === selected));
  const shown: MapPoint[] = [];
  const names = new Set<string>();
  for (const { id, at } of order) {
    if (shown.every((other) => Math.abs(other.x - at.x) > LABEL_WIDTH || Math.abs(other.y - at.y) > LABEL_HEIGHT)) {
      shown.push(at);
      names.add(id);
    }
  }
  return names;
}

/**
 * A straight line between two map points, split where the shorter way round crosses 180 degrees, so a link between
 * 170 E and 170 W leaves the map on one edge and comes back on the other.
 */
export function wrapSegment(a: MapPoint, b: MapPoint): [MapPoint, MapPoint][] {
  const dx = b.x - a.x;
  if (Math.abs(dx) <= 0.5) {
    return [[a, b]];
  }
  const shifted = { x: b.x - Math.sign(dx), y: b.y };
  const edge = dx > 0 ? 0 : 1;
  const t = (edge - a.x) / (shifted.x - a.x);
  const y = a.y + (shifted.y - a.y) * t;
  return [
    [a, { x: edge, y }],
    [{ x: 1 - edge, y }, b],
  ];
}
