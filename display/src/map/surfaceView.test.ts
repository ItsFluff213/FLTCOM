import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { parseServerMessage, PROTOCOL_VERSION, type Fleet, type ReliefTile, type ScanCoverage } from "../protocol.gen.ts";
import {
  BASE_LEVEL,
  clampView,
  covered,
  decodeTile,
  detailLevel,
  fromScreen,
  HOME_VIEW,
  labelled,
  landedOn,
  MAX_ZOOM,
  panBy,
  REQUEST_LIMIT,
  shadeTile,
  SurfaceStore,
  tilesIn,
  tilesToRequest,
  toScreen,
  visibleRect,
  wrapSegment,
  zoomAt,
} from "./surfaceView.ts";

const size = { width: 1000, height: 500 };

function relief(level: number, x: number, y: number, values: number[], min = 0, max = 1000): ReliefTile {
  const bytes = new Uint8Array(values.length * 2);
  values.forEach((value, i) => {
    bytes[2 * i] = value & 0xff;
    bytes[2 * i + 1] = value >> 8;
  });
  const side = Math.sqrt(values.length);
  return { protocolVersion: PROTOCOL_VERSION, type: "relief", body: "Mun", level, x, y, width: side, height: side, minAltitude: min, maxAltitude: max, heights: btoa(String.fromCharCode(...bytes)) };
}


describe("surface view zoom and pan", () => {
  it("fits the whole 2:1 map at zoom 1 and maps screen and map points both ways", () => {
    expect(toScreen(HOME_VIEW, size, { x: 0, y: 0 })).toEqual({ x: 0, y: 0 });
    expect(toScreen(HOME_VIEW, size, { x: 1, y: 1 })).toEqual({ x: 1000, y: 500 });
    const view = { zoom: 4, cx: 0.3, cy: 0.6 };
    const back = fromScreen(view, size, toScreen(view, size, { x: 0.27, y: 0.61 }));
    expect(back.x).toBeCloseTo(0.27, 12);
    expect(back.y).toBeCloseTo(0.61, 12);
  });

  it("zooms about the cursor: the spot under it stays under it", () => {
    const cursor = { x: 800, y: 120 };
    const before = fromScreen(HOME_VIEW, size, cursor);
    const zoomed = zoomAt(HOME_VIEW, size, 3, cursor);
    expect(zoomed.zoom).toBe(3);
    const after = fromScreen(zoomed, size, cursor);
    expect(after.x).toBeCloseTo(before.x, 12);
    expect(after.y).toBeCloseTo(before.y, 12);
  });

  it("keeps the zoom between whole-map and the maximum, and the map covering the view", () => {
    expect(zoomAt(HOME_VIEW, size, 0.2, { x: 10, y: 10 })).toEqual(HOME_VIEW);
    expect(zoomAt(HOME_VIEW, size, 1e6, { x: 500, y: 250 }).zoom).toBe(MAX_ZOOM);
    const dragged = panBy({ zoom: 2, cx: 0.5, cy: 0.5 }, size, 10_000, -10_000);
    expect(dragged).toEqual({ zoom: 2, cx: 0.25, cy: 0.75 });
    expect(visibleRect(dragged, size)).toEqual({ x0: 0, y0: 0.5, x1: 0.5, y1: 1 });
    expect(clampView({ zoom: Number.NaN, cx: Number.NaN, cy: 2 }, size)).toEqual(HOME_VIEW);
  });

  it("centres a map that is narrower than a tall view", () => {
    const tall = { width: 400, height: 900 };
    expect(clampView({ zoom: 1, cx: 0.1, cy: 0.9 }, tall)).toEqual({ zoom: 1, cx: 0.5, cy: 0.5 });
  });

  it("pans by the drag in pixels", () => {
    const moved = panBy({ zoom: 4, cx: 0.5, cy: 0.5 }, size, 100, 50);
    expect(moved.cx).toBeCloseTo(0.5 - 100 / 4000, 12);
    expect(moved.cy).toBeCloseTo(0.5 - 50 / 2000, 12);
  });
});

describe("relief tiles", () => {
  it("asks for the backdrop at zoom 1 and finer tiles, nearest the middle first, when zoomed in", () => {
    const home = tilesToRequest(HOME_VIEW, size);
    expect(home).toHaveLength(32);
    expect(home.every((key) => key.level === BASE_LEVEL)).toBe(true);
    const close = { zoom: 16, cx: 0.3, cy: 0.45 };
    const level = detailLevel(close, size);
    expect(level).toBeGreaterThan(BASE_LEVEL);
    const keys = tilesToRequest(close, size);
    expect(keys.length).toBeLessThanOrEqual(REQUEST_LIMIT);
    expect(keys[0]).toEqual({ level, x: Math.floor(0.3 * 2 ** (level + 1)), y: Math.floor(0.45 * 2 ** level) });
    expect(keys.filter((key) => key.level === level).length).toBeLessThan(REQUEST_LIMIT);
  });

  it("lists the tiles of a level touching a rectangle, without spilling past an edge", () => {
    expect(tilesIn(0, { x0: 0, y0: 0, x1: 1, y1: 1 })).toHaveLength(2);
    expect(tilesIn(1, { x0: 0.25, y0: 0, x1: 0.5, y1: 0.5 })).toEqual([{ level: 1, x: 1, y: 0 }]);
  });

  it("decodes heights between the tile's lowest and highest sample and refuses a short tile", () => {
    const tile = decodeTile(relief(3, 1, 2, [0, 65535, 32768, 0], -200, 800))!;
    expect(Array.from(tile.heights).map(Math.round)).toEqual([-200, 800, 300, -200]);
    expect(decodeTile({ ...relief(3, 1, 2, [0, 1, 2, 3]), width: 3 })).toBeNull();
  });

  it("answers the height under a point from the finest tile it has", () => {
    const store = new SurfaceStore();
    store.add(relief(0, 0, 0, [0, 0, 0, 0], 100, 100));
    expect(store.altitudeAt("Mun", { x: 0.1, y: 0.1 })).toBe(100);
    store.add(relief(1, 0, 0, [65535, 0, 0, 0], 0, 500));
    expect(store.altitudeAt("Mun", { x: 0.05, y: 0.1 })).toBe(500);
    expect(store.altitudeAt("Mun", { x: 0.2, y: 0.1 })).toBe(0);
    expect(store.altitudeAt("Mun", { x: 0.9, y: 0.9 })).toBeNull();
    expect(store.altitudeAt("Minmus", { x: 0.1, y: 0.1 })).toBeNull();
  });

  it("forgets the oldest tiles past its limit and counts every arrival", () => {
    const store = new SurfaceStore(2);
    store.add(relief(1, 0, 0, [1, 1, 1, 1]));
    store.add(relief(1, 1, 0, [1, 1, 1, 1]));
    store.add(relief(1, 2, 0, [1, 1, 1, 1]));
    expect(store.tile("Mun", 1, 0, 0)).toBeUndefined();
    expect(store.tile("Mun", 1, 2, 0)).toBeDefined();
    expect(store.version).toBe(3);
  });

  it("shades every sample opaque and colours ground below sea level blue, but only where there can be a sea", () => {
    const tile = decodeTile(relief(0, 0, 0, [1000, 0, 1000, 0], -500, 3000))!;
    const wet = shadeTile(tile, 200_000, 3000, true, null);
    expect([...wet.filter((_, i) => i % 4 === 3)]).toEqual([255, 255, 255, 255]);
    expect(wet[2]!).toBeGreaterThan(wet[0]!);
    expect(wet[2]!).toBeGreaterThan(wet[1]!);
    const dry = shadeTile(tile, 200_000, 3000, false, null);
    expect(dry[2]!).toBeLessThan(dry[0]!);
  });
});

/** Coverage with only the cells for which `mapped(row, column)` holds. */
function coverage(mapped: (row: number, column: number) => boolean): ScanCoverage {
  const bits = new Uint8Array((360 * 180) / 8);
  let count = 0;
  for (let row = 0; row < 180; row++) {
    for (let column = 0; column < 360; column++) {
      if (mapped(row, column)) {
        const i = row * 360 + column;
        bits[i >> 3]! |= 1 << (i & 7);
        count++;
      }
    }
  }
  let text = "";
  bits.forEach((byte) => (text += String.fromCharCode(byte)));
  return { protocolVersion: PROTOCOL_VERSION, type: "scanCoverage", body: "Mun", width: 360, height: 180, fraction: count / 64800, cells: btoa(text) };
}

describe("SCANsat coverage", () => {
  it("reads one bit per degree cell, north-west first", () => {
    const store = new SurfaceStore();
    store.add(coverage((row, column) => row < 90 && column < 180));
    const mun = store.coverageOf("Mun")!;
    expect(mun.fraction).toBeCloseTo(0.25, 12);
    expect(covered(mun, { x: 0.1, y: 0.1 })).toBe(true);
    expect(covered(mun, { x: 0.6, y: 0.1 })).toBe(false);
    expect(covered(mun, { x: 0.1, y: 0.6 })).toBe(false);
    expect(covered(mun, { x: 1, y: 1 })).toBe(false);
    expect(store.coverageOf("Minmus")).toBeUndefined();
  });

  it("ignores coverage too short for its size", () => {
    const store = new SurfaceStore();
    store.add({ ...coverage(() => true), cells: btoa("x") });
    expect(store.coverageOf("Mun")).toBeUndefined();
    expect(store.version).toBe(0);
  });

  it("leaves the relief transparent where nothing is mapped", () => {
    const store = new SurfaceStore();
    store.add(coverage((_, column) => column < 180));
    const tile = decodeTile(relief(0, 0, 0, [100, 200, 300, 400]))!;
    const west = shadeTile(tile, 200_000, 7000, false, store.coverageOf("Mun")!);
    expect([...west.filter((_, i) => i % 4 === 3)]).toEqual([255, 255, 255, 255]);
    const east = shadeTile({ ...tile, x: 1 }, 200_000, 7000, false, store.coverageOf("Mun")!);
    expect([...east.filter((_, i) => i % 4 === 3)]).toEqual([0, 0, 0, 0]);
    expect([...shadeTile({ ...tile, x: 1 }, 200_000, 7000, false, null).filter((_, i) => i % 4 === 3)]).toEqual([255, 255, 255, 255]);
  });
});

describe("landed craft", () => {
  it("puts the craft on the ground of this body on its map, and nothing else", () => {
    const parsed = parseServerMessage(readFileSync(new URL("../../../tests/fixtures/telemetry/kerbin-small.json", import.meta.url), "utf8"));
    if (!parsed.ok || parsed.message.type !== "fleet") {
      throw new Error("bad fixture");
    }
    const fleet: Fleet = parsed.message;
    const mun = landedOn(fleet.vessels, "Mun");
    expect(mun.map(({ vessel }) => [vessel.name, vessel.vesselType])).toEqual([
      ["Mun Lander 2", "lander"],
      ["Mun Base Prime", "base"],
      ["Mun Rover 1", "rover"],
    ]);
    expect(mun[1]!.point.x).toBeCloseTo((180 - 51.2) / 360, 6);
    expect(mun[1]!.point.y).toBeCloseTo((90 - 3.45) / 180, 6);
    expect(landedOn(fleet.vessels, "Kerbin").map(({ vessel }) => vessel.name)).toContain("KSC Rover");
    expect(landedOn(fleet.vessels, "Minmus")).toEqual([]);
  });

  it("names the selected craft first and leaves out names that would overlap one already shown", () => {
    const markers = [
      { id: "a", at: { x: 100, y: 100 } },
      { id: "b", at: { x: 130, y: 105 } },
      { id: "c", at: { x: 130, y: 140 } },
      { id: "d", at: { x: 400, y: 100 } },
    ];
    expect([...labelled(markers, null)]).toEqual(["a", "c", "d"]);
    expect([...labelled(markers, "b")]).toEqual(["b", "c", "d"]);
  });
});

describe("wrapSegment", () => {
  it("keeps a short line whole", () => {
    expect(wrapSegment({ x: 0.2, y: 0.5 }, { x: 0.4, y: 0.5 })).toEqual([[{ x: 0.2, y: 0.5 }, { x: 0.4, y: 0.5 }]]);
  });

  it("splits a line the short way across 180 degrees", () => {
    const [left, right] = wrapSegment({ x: 0.95, y: 0.4 }, { x: 0.05, y: 0.6 });
    expect(left![0]).toEqual({ x: 0.95, y: 0.4 });
    expect(left![1].x).toBe(1);
    expect(left![1].y).toBeCloseTo(0.5, 12);
    expect(right![0].x).toBe(0);
    expect(right![1]).toEqual({ x: 0.05, y: 0.6 });
  });
});
