import { describe, expect, it } from "vitest";
import { PROTOCOL_VERSION, type DescentPhase, type Missions, type OperationState, type OperationStatus } from "../protocol.gen.ts";
import { DEFAULT_MUSIC, moodOf, parseMusicSettings, swells } from "./music.ts";

const burn = { vesselId: 1, label: "CIRC", nodeUt: 100, startUt: 100, duration: 30, deltaV: 200 };

const op = (state: OperationState, extra: Partial<OperationStatus> = {}): OperationStatus =>
  ({
    id: "op-1",
    codename: "SILVER HERON",
    change: { kind: "circularize" },
    description: "circularize",
    state,
    burns: [burn, { ...burn, label: "TRIM", nodeUt: 900, startUt: 900 }],
    burnIndex: 0,
    deltaVDone: 0,
    note: null,
    landingPrediction: null,
    alarm: null,
    descent: null,
    ...extra,
  }) as OperationStatus;

const descent = (phase: DescentPhase) => ({ phase, altitude: 500, verticalSpeed: -20, miss: 10, terrainFloor: null, stopping: false, touchdown: null });
const at = (ut: number, ...operations: OperationStatus[]): Missions => ({ protocolVersion: PROTOCOL_VERSION, type: "missions", ut, operations, prompts: [] });

describe("music mood", () => {
  it("stays calm with no telemetry, no operations, or an operation coasting to its burn", () => {
    expect(moodOf(null)).toBe("calm");
    expect(moodOf(at(0))).toBe("calm");
    expect(moodOf(at(0, op("waiting")))).toBe("calm");
  });

  it("turns tense while a burn fires", () => {
    expect(moodOf(at(110, op("executing")))).toBe("tension");
  });

  it("stays calm while the ship only turns toward a burn that has not lit", () => {
    expect(moodOf(at(80, op("executing")))).toBe("calm");
  });

  it("turns tense while a descent flies and calms down on the ground", () => {
    expect(moodOf(at(5000, op("executing", { descent: descent("coast") })))).toBe("tension");
    expect(moodOf(at(5000, op("executing", { descent: descent("landed") })))).toBe("calm");
  });

  it("stays calm for an operation in hold, even mid-descent", () => {
    expect(moodOf(at(110, op("hold", { descent: descent("brake") })))).toBe("calm");
  });
});

describe("music swell", () => {
  it("swells when a burn finishes and the operation moves on or completes", () => {
    expect(swells(at(120, op("executing")), at(131, op("waiting", { burnIndex: 1 })))).toBe(true);
    expect(swells(at(120, op("executing")), at(131, op("done")))).toBe(true);
  });

  it("swells on touchdown", () => {
    expect(swells(at(0, op("executing", { descent: descent("final") })), at(1, op("executing", { descent: descent("landed") })))).toBe(true);
  });

  it("does not swell for a burn that was cut short or went wrong", () => {
    for (const state of ["hold", "missed", "aborted", "scrubbed"] as const) {
      expect(swells(at(120, op("executing")), at(121, op(state)))).toBe(false);
    }
  });

  it("does not swell while a burn keeps firing, nor for an operation seen for the first time", () => {
    expect(swells(at(110, op("executing")), at(111, op("executing")))).toBe(false);
    expect(swells(null, at(131, op("done")))).toBe(false);
  });
});

describe("music settings", () => {
  it("starts switched off at half volume", () => {
    expect(parseMusicSettings(null)).toEqual(DEFAULT_MUSIC);
    expect(DEFAULT_MUSIC.on).toBe(false);
  });

  it("keeps a saved choice and drops what does not fit", () => {
    expect(parseMusicSettings('{"on":true,"volume":0.2}')).toEqual({ on: true, volume: 0.2 });
    expect(parseMusicSettings('{"on":"yes","volume":4}')).toEqual(DEFAULT_MUSIC);
    expect(parseMusicSettings("not json")).toEqual(DEFAULT_MUSIC);
  });
});
