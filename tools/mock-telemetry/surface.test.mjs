import assert from "node:assert/strict";
import { describe, it } from "node:test";
import { PROTOCOL_VERSION, parseServerMessage } from "../../display/src/protocol.gen.ts";
import { coverageMessage, mapped, reliefMessage, terrainAltitude, validTile } from "./surface.mjs";

const parse = (message) => {
  const parsed = parseServerMessage(JSON.stringify({ ...message, protocolVersion: PROTOCOL_VERSION }));
  assert.ok(parsed.ok, JSON.stringify(parsed.ok ? null : parsed.error));
  return parsed.message;
};

describe("mock surface", () => {
  it("makes relief tiles the display can read, quantized between their lowest and highest sample", () => {
    const tile = parse(reliefMessage("Mun", 7061, 2, 3, 1));
    assert.equal(tile.type, "relief");
    const heights = new Uint16Array(Buffer.from(tile.heights, "base64").buffer.slice(0));
    assert.equal(Buffer.from(tile.heights, "base64").length, 64 * 64 * 2);
    assert.ok(tile.maxAltitude > tile.minAltitude);
    assert.ok(heights.includes(0) && heights.includes(65535));
  });

  it("has no seam at 180 degrees and keeps ocean worlds partly below sea level", () => {
    assert.ok(Math.abs(terrainAltitude("Mun", 7061, 10, 179.999) - terrainAltitude("Mun", 7061, 10, -179.999)) < 5);
    const samples = Array.from({ length: 200 }, (_, i) => terrainAltitude("Kerbin", 6767, (i % 20) * 8 - 76, i * 1.8 - 180));
    assert.ok(samples.some((h) => h < 0) && samples.some((h) => h > 0));
  });

  it("maps Kerbin fully, the Mun partly around the landing area, and nothing else", () => {
    assert.equal(parse(coverageMessage("Kerbin")).fraction, 1);
    assert.equal(parse(coverageMessage("Minmus")).fraction, 0);
    const mun = parse(coverageMessage("Mun"));
    assert.ok(mun.fraction > 0.1 && mun.fraction < 0.6, `Mun coverage ${mun.fraction}`);
    assert.ok(mapped("Mun", 3.2, -51.7));
    const cells = Buffer.from(mun.cells, "base64");
    const bit = (lat, lon) => {
      const i = Math.floor(89.5 - lat) * 360 + Math.floor(lon + 179.5);
      return (cells[i >> 3] >> (i & 7)) & 1;
    };
    assert.equal(bit(3.5, -51.5), 1);
    assert.equal(bit(-40.5, 100.5), mapped("Mun", -40.5, 100.5) ? 1 : 0);
  });

  it("knows which tiles exist", () => {
    assert.ok(validTile(0, 1, 0));
    assert.ok(!validTile(0, 2, 0));
    assert.ok(!validTile(8, 0, 0));
  });
});
