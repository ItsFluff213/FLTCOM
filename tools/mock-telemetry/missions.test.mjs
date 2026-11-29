import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";
import { CHANGE_KINDS, parseServerMessage } from "../../display/src/protocol.gen.ts";
import { createMissions, descentAt, landingSpot, overrideSafety } from "./missions.mjs";

const dir = resolve(dirname(fileURLToPath(import.meta.url)), "../../tests/fixtures/telemetry");
const fleet = JSON.parse(readFileSync(join(dir, "kerbin-small.json"), "utf8"));
const valid = (message) => assert.equal(parseServerMessage(JSON.stringify({ ...message, protocolVersion: fleet.protocolVersion })).ok, true, JSON.stringify(message).slice(0, 300));
const land = (site, latitude = 0, longitude = 0) => ({ kind: "land", altitude: null, periapsis: null, inclination: null, lan: null, body: null, targetVesselId: null, targetPortId: null, landing: { site, latitude, longitude, exact: null }, autoSystems: null, endOfLife: null, override: null });
const brief = (vesselId, change) => ({ type: "brief", requestId: 1, vesselId, groupId: null, change, codename: null, pinnedStage: null });

describe("mock briefing for every operation kind", () => {
  const blank = { altitude: null, periapsis: null, inclination: null, lan: null, body: null, targetVesselId: null, targetPortId: null, landing: null, autoSystems: null, endOfLife: null, override: null };
  const fields = {
    changeApoapsis: { altitude: 300_000 }, changePeriapsis: { altitude: 75_000 }, changeInclination: { inclination: 0.2 }, circularOrbit: { altitude: 150_000 },
    raiseApoapsis: { altitude: 50_000 }, spreadEvenly: { altitude: 150_000 }, transfer: { body: "Mun", altitude: 30_000 }, rendezvous: { targetVesselId: 1102 },
    dock: { targetVesselId: 1102 }, land: { landing: { site: "launchPad", latitude: 0, longitude: 0, exact: null } }, deployConstellation: { altitude: 150_000 },
  };

  for (const kind of CHANGE_KINDS) {
    it(`plans ${kind} with at least one burn`, () => {
      const briefing = createMissions().brief(fleet, brief(kind === "launch" ? 1105 : 1101, { ...blank, ...fields[kind], kind }));
      valid(briefing);
      assert.equal(briefing.error, null);
      assert.ok(briefing.burns.length > 0);
    });
  }

  it("raises a single vessel's apoapsis by the asked amount", () => {
    const station = fleet.vessels.find((vessel) => vessel.id === 1101).location.orbit;
    const briefing = createMissions().brief(fleet, brief(1101, { ...blank, kind: "raiseApoapsis", altitude: 50_000 }));
    const after = briefing.burns.at(-1).orbitAfter;
    assert.equal(briefing.burns[0].label, "RAISE APOAPSIS BURN");
    assert.ok(Math.abs(after.semiMajorAxis * (1 + after.eccentricity) - station.semiMajorAxis * (1 + station.eccentricity) - 50_000) < 1);
  });
});

describe("mock flight safety", () => {
  const circularize = { kind: "circularize", altitude: null, periapsis: null, inclination: null, lan: null, body: null, targetVesselId: null, targetPortId: null, landing: null, autoSystems: null, endOfLife: null, override: null };
  it("holds an operation on impact course and lets a recovery on the same vessel supersede it", () => {
    const missions = createMissions();
    const first = missions.brief(fleet, brief(1107, circularize));
    assert.equal(missions.approve({ type: "approve", operationId: first.operationId, codename: "BRIGHT WARDEN" }, fleet.ut), true);
    const second = missions.brief(fleet, brief(1107, circularize));
    assert.equal(missions.approve({ type: "approve", operationId: second.operationId, codename: "LUNAR HERON" }, fleet.ut), false, "one operation per vessel");
    missions.impact(fleet);
    let snapshot = missions.snapshot(fleet.ut);
    valid(snapshot);
    assert.equal(snapshot.operations[0].state, "hold");
    assert.deepEqual(snapshot.operations[0].alarm, { kind: "impact", body: "Mun", text: "on impact course with Mun, periapsis -56.7 km" });
    const recovery = missions.brief(fleet, brief(1107, circularize));
    assert.equal(missions.approve({ type: "approve", operationId: recovery.operationId, codename: "RAISE" }, fleet.ut), true);
    snapshot = missions.snapshot(fleet.ut);
    assert.equal(snapshot.operations[0].state, "aborted");
    assert.equal(snapshot.operations[0].alarm, null);
    assert.equal(snapshot.operations.at(-1).state, "waiting");
  });
});

describe("mock direct landing", () => {
  it("lands on the Mun straight from Kerbin orbit and weighs it against capturing first", () => {
    const briefing = createMissions().brief(fleet, brief(1101, { ...land("custom", 0.05, 1), body: "Mun" }));
    valid(briefing);
    assert.equal(briefing.error, null);
    assert.deepEqual(briefing.burns.map((burn) => burn.label), ["LEAVE FOR MUN", "LANDING AIM", "DESCENT"]);
    assert.equal(briefing.approach.body, "Mun");
    assert.ok(briefing.approach.arrivalSpeed > 500);
    assert.ok(Math.abs(briefing.approach.deltaV - briefing.requiredDeltaV) < 1e-6);
    assert.ok(briefing.approach.captureDeltaV > 0);
  });

  it("refuses a body with air", () => {
    const briefing = createMissions().brief(fleet, brief(1101, { ...land("custom", 0, 0), body: "Duna" }));
    valid(briefing);
    assert.match(briefing.error ?? briefing.contingencies.map((note) => note.text).join(" "), /ATMOSPHERE|ONLY MOONS/);
  });
});

describe("mock landing", () => {
  it("briefs a deorbit and a descent to the launch pad, and the approved operation predicts the touchdown there", () => {
    const missions = createMissions();
    const briefing = missions.brief(fleet, brief(1101, land("launchPad")));
    valid(briefing);
    assert.equal(briefing.error, null);
    assert.deepEqual(briefing.burns.map((burn) => burn.label), ["DEORBIT", "DESCENT"]);
    assert.ok(briefing.burns[0].prograde < 0, "the deorbit burns retrograde");
    assert.equal(missions.approve({ type: "approve", operationId: briefing.operationId, codename: briefing.codename }, fleet.ut), true);
    const snapshot = missions.snapshot(fleet.ut);
    valid(snapshot);
    const prediction = snapshot.operations[0].landingPrediction;
    assert.deepEqual({ latitude: prediction.latitude, longitude: prediction.longitude }, landingSpot({ site: "launchPad", latitude: 0, longitude: 0 }));
    assert.ok(prediction.ut > briefing.burns[1].startUt);
  });

  it("lands at custom coordinates on the Mun but refuses the launch pad there", () => {
    const missions = createMissions();
    const custom = missions.brief(fleet, brief(1107, land("custom", 0.1, 0.5)));
    valid(custom);
    assert.equal(custom.error, null);
    assert.match(custom.description, /^land at 5\.73 N 28\.65 E/);
    const pad = missions.brief(fleet, brief(1107, land("launchPad")));
    valid(pad);
    assert.match(pad.error, /HOME PLANET/);
  });

  it("checks the ground at a custom target and aims a steep one at the flat spot nearby, or warns amber when asked for the exact spot", () => {
    const DEG = Math.PI / 180;
    const steep = createMissions().brief(fleet, brief(1107, land("custom", 0.1 * DEG, 0.5 * DEG)));
    valid(steep);
    assert.ok(steep.siteCheck.slope > steep.siteCheck.limit);
    assert.ok(steep.siteCheck.flatSpot.slope <= steep.siteCheck.limit);
    assert.ok(steep.siteCheck.flatSpot.distance <= steep.siteCheck.searchRadius);
    assert.equal(steep.siteCheck.aimedAtFlatSpot, true);
    assert.equal(steep.change.landing.latitude, steep.siteCheck.flatSpot.latitude);
    assert.ok(!steep.contingencies.some((note) => note.text.startsWith("landing site")), "aimed at the flat spot, nothing to warn of");
    const exact = createMissions().brief(fleet, brief(1107, { ...land("custom", 0.1 * DEG, 0.5 * DEG), landing: { site: "custom", latitude: 0.1 * DEG, longitude: 0.5 * DEG, exact: true } }));
    valid(exact);
    assert.equal(exact.siteCheck.aimedAtFlatSpot, false);
    assert.equal(exact.change.landing.latitude, 0.1 * DEG);
    assert.ok(exact.contingencies.some((note) => note.severity === "amber" && /^landing site slopes .*use flat spot$/.test(note.text)));
    assert.ok(!exact.contingencies.some((note) => note.severity === "red" && note.text.startsWith("landing site")), "a steep site warns but does not block");
    const { latitude, longitude } = steep.siteCheck.flatSpot;
    const moved = createMissions().brief(fleet, brief(1107, land("custom", latitude, longitude)));
    assert.ok(moved.siteCheck.slope <= moved.siteCheck.limit, "the flat spot checks flat when briefed");
    assert.ok(!moved.contingencies.some((note) => note.text.startsWith("landing site")));
    const pad = createMissions().brief(fleet, brief(1101, land("launchPad")));
    assert.equal(pad.siteCheck, null);
  });
});

describe("mock auto systems", () => {
  it("briefs a stage plan and the automatic actions, and lists none beyond the old staging when switched off", () => {
    const briefing = createMissions().brief(fleet, brief(1101, land("launchPad")));
    valid(briefing);
    assert.ok(briefing.stagePlan.length > 0);
    assert.deepEqual(briefing.stagePlan.map((step) => [step.stage, step.does, step.when]), [[0, "light 1 engine", "at the first burn"]]);
    assert.ok(briefing.autoActions.some((action) => action.text.startsWith("lower landing gear")));
    const off = createMissions().brief(fleet, brief(1101, { ...land("launchPad"), autoSystems: false }));
    assert.deepEqual(off.autoActions.map((action) => action.text), ["auto systems off: no gear, fairing or panel actions; staging only as before (ascent, landing, a flamed-out node burn)"]);
  });
});

describe("mock descent", () => {
  it("reports the descent phases in order down to the ground", () => {
    const phases = [0, 0.3, 0.7, 0.95, 1].map((f) => descentAt(f).phase);
    assert.deepEqual(phases, ["correct", "coast", "brake", "final", "landed"]);
    assert.equal(descentAt(1).altitude, 0);
  });

  it("flies the descent burn with a live reading, and a release holds it on the red alert", () => {
    const missions = createMissions();
    const briefing = missions.brief(fleet, brief(1101, land("launchPad")));
    missions.approve({ type: "approve", operationId: briefing.operationId, codename: briefing.codename }, fleet.ut);
    const descent = briefing.burns[1];
    for (let ut = fleet.ut; ut < descent.startUt + descent.duration / 2; ut += 5) {
      missions.tick(ut, 5);
    }
    let operation = missions.snapshot(fleet.ut).operations[0];
    assert.equal(operation.state, "executing");
    assert.ok(operation.descent, "a descending landing carries its reading");
    missions.release();
    const snapshot = missions.snapshot(fleet.ut);
    valid(snapshot);
    operation = snapshot.operations[0];
    assert.equal(operation.state, "hold");
    assert.equal(operation.alarm.kind, "impact");
  });
});

describe("override safety", () => {
  const red = { burns: [{ deltaV: 1 }], contingencies: [{ severity: "red", vesselId: 1, text: "NO COMMNET LINK" }], canApprove: false };
  it("demotes reds to amber and allows approval when the request overrides", () => {
    const done = overrideSafety(red, { override: true });
    assert.equal(done.canApprove, true);
    assert.deepEqual(done.contingencies, [{ severity: "amber", vesselId: 1, text: "OVERRIDDEN: NO COMMNET LINK" }]);
  });
  it("leaves the briefing alone without an override or without burns", () => {
    assert.equal(overrideSafety(red, { override: null }), red);
    assert.equal(overrideSafety({ ...red, burns: [] }, { override: true }).canApprove, false);
  });
});
