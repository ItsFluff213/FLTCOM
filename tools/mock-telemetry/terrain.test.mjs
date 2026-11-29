import assert from "node:assert/strict";
import { describe, it } from "node:test";
import { score, siteCheck, spotSlope, survey, warnings } from "./terrain.mjs";

const MUN = { name: "Mun", radius: 200_000 };
const KERBIN = { name: "Kerbin", radius: 600_000 };
const DEG = Math.PI / 180;

describe("mock surface analyser", () => {
  it("reads the home planet round the launch site as level and keeps the target", () => {
    const read = survey(KERBIN, -0.0017, -1.3);
    assert.equal(read.steep, false);
    assert.equal(read.flatSpot, null);
    assert.equal(siteCheck(read, true).aimedAtFlatSpot, false);
    assert.deepEqual(warnings(read, 1, true), []);
  });

  it("trades distance for room the way the plugin does: two metres per metre of room, room capped at 150 m", () => {
    assert.equal(score({ distance: 600, room: 150 }), 300);
    assert.equal(score({ distance: 600, room: 400 }), 300);
    assert.equal(score({ distance: 200, room: 50 }), 100);
  });

  it("moves a steep target to level ground and names the cramped nearer spot it passed over", () => {
    const read = survey(MUN, 0.003, 0.002);
    assert.ok(read.steep);
    assert.ok(read.flatSpot.slope <= read.limit);
    assert.ok(spotSlope(MUN, read.flatSpot.latitude, read.flatSpot.longitude) <= 5 * DEG);
    const check = siteCheck(read, true);
    assert.equal(check.aimedAtFlatSpot, true);
    assert.match(check.reason, /^target slopes [\d.]+°, over the 5\.0° this lander stands on; aiming at level ground \d+ m [NESW]{1,2} /);
    if (read.nearest) {
      assert.ok(read.nearest.distance < read.flatSpot.distance && read.nearest.room < read.flatSpot.room);
    }
  });
});
