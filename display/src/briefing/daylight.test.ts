import { describe, expect, it } from "vitest";
import type { Body, Orbit } from "../protocol.gen.ts";
import { daylightAt, heliocentric, moonSpot, nightOutline, subsolarPoint, sunElevation } from "./daylight.ts";

const RAD = Math.PI / 180;
/** A gravity so weak the orbits stand still over these tests' few thousand seconds, so only the turn of the body moves the sun. */
const STILL = 1e-20;

const circle = (referenceBody: string, radius: number, angleDeg: number, inclinationDeg = 0): Orbit => ({
  referenceBody,
  semiMajorAxis: radius,
  eccentricity: 0,
  inclination: inclinationDeg * RAD,
  longitudeOfAscendingNode: 0,
  argumentOfPeriapsis: angleDeg * RAD,
  meanAnomaly: 0,
});

const body = (name: string, orbit: Orbit | null, rotationAngleDeg = 0, rotationPeriod = 1000): Body => ({
  name,
  orbit,
  radius: 10,
  gravParameter: STILL,
  sphereOfInfluence: orbit ? 1e6 : null,
  atmosphereHeight: 0,
  rotationPeriod,
  rotationAngle: rotationAngleDeg * RAD,
  highestTerrainAltitude: 0,
  color: "#ffffff",
  texture: null,
});

const sun = body("Sun", null);

describe("subsolar point", () => {
  it("is at 180 for a body on the star's +x side with longitude 0 pointing +x", () => {
    const spot = subsolarPoint([sun, body("Kerbin", circle("Sun", 1000, 0))], "Kerbin")!;
    expect(spot.latitudeDeg).toBeCloseTo(0, 9);
    expect(Math.abs(spot.longitudeDeg)).toBeCloseTo(180, 9);
  });

  it("moves west by the body's turn: a quarter turn puts it at 90 E", () => {
    const turned = subsolarPoint([sun, body("Kerbin", circle("Sun", 1000, 0), 90)], "Kerbin")!;
    expect(turned.longitudeDeg).toBeCloseTo(90, 9);
    const later = subsolarPoint([sun, body("Kerbin", circle("Sun", 1000, 0))], "Kerbin", 250)!;
    expect(later.longitudeDeg).toBeCloseTo(90, 9);
  });

  it("adds a moon's orbit to its planet's: planet at +x, moon at +y of it, sun to the south-west at 135 W", () => {
    const bodies = [sun, body("Kerbin", circle("Sun", 100, 0)), body("Mun", circle("Kerbin", 100, 90))];
    const helio = heliocentric(bodies, "Mun")!;
    expect(helio.x).toBeCloseTo(100, 9);
    expect(helio.y).toBeCloseTo(100, 9);
    expect(subsolarPoint(bodies, "Mun")!.longitudeDeg).toBeCloseTo(-135, 9);
  });

  it("goes south when the body is north of the star's plane", () => {
    const spot = subsolarPoint([sun, body("Moho", circle("Sun", 1000, 90, 10))], "Moho")!;
    expect(spot.latitudeDeg).toBeCloseTo(-10, 9);
    expect(spot.longitudeDeg).toBeCloseTo(-90, 9);
  });

  it("leaves the star and unknown bodies without a night", () => {
    expect(subsolarPoint([sun], "Sun")).toBeNull();
    expect(subsolarPoint([sun], "Kerbin")).toBeNull();
  });
});

describe("sun elevation", () => {
  it("is 90 under the sun, 0 a quarter round, -90 opposite", () => {
    const overhead = { latitudeDeg: 0, longitudeDeg: 30 };
    expect(sunElevation(overhead, { latitudeDeg: 0, longitudeDeg: 30 })).toBeCloseTo(90, 6);
    expect(sunElevation(overhead, { latitudeDeg: 0, longitudeDeg: 120 })).toBeCloseTo(0, 6);
    expect(sunElevation(overhead, { latitudeDeg: 0, longitudeDeg: -150 })).toBeCloseTo(-90, 6);
    expect(sunElevation(overhead, { latitudeDeg: 90, longitudeDeg: 0 })).toBeCloseTo(0, 6);
  });
});

describe("night outline", () => {
  it("at an equinox is dark over the half of the map away from the sun", () => {
    const { area } = nightOutline({ latitudeDeg: 0, longitudeDeg: 0 });
    const top = (x: number) => area.find((point) => Math.abs(point.x - x) < 1e-9)!.y;
    expect(top(0.5)).toBeCloseTo(1, 6);
    expect(top(0)).toBeCloseTo(0, 6);
    expect(top(1)).toBeCloseTo(0, 6);
  });

  it("follows the curve: with the sun at 10 N over 0, the terminator is at 80 S under it and 80 N opposite, the south pole dark", () => {
    const sunAt = { latitudeDeg: 10, longitudeDeg: 0 };
    const { edge, area } = nightOutline(sunAt);
    const under = edge.find((point) => Math.abs(point.x - 0.5) < 1e-9)!;
    expect(90 - under.y * 180).toBeCloseTo(-80, 6);
    expect(90 - edge[0]!.y * 180).toBeCloseTo(80, 6);
    expect(area.at(-1)!.y).toBe(1);
    for (const point of edge.filter((_, i) => i % 30 === 0)) {
      const latitude = 90 - point.y * 180;
      const longitude = point.x * 360 - 180;
      expect(sunElevation(sunAt, { latitudeDeg: latitude - 1, longitudeDeg: longitude })).toBeLessThan(0.0001);
      expect(sunElevation(sunAt, { latitudeDeg: Math.min(90, latitude + 1), longitudeDeg: longitude })).toBeGreaterThan(-0.0001);
    }
  });

  it("closes over the north pole while the sun is south", () => {
    expect(nightOutline({ latitudeDeg: -5, longitudeDeg: 40 }).area.at(-1)!.y).toBe(0);
  });
});

describe("moon spot", () => {
  const whole = { x0: 0, y0: 0, x1: 1, y1: 1 };
  const same = (point: { x: number; y: number }) => point;

  it("sits on the antisolar point when nothing is there", () => {
    expect(moonSpot({ latitudeDeg: 0, longitudeDeg: 0 }, whole, same, whole, [], 0.05)).toEqual({ x: 1, y: 0.5 });
    expect(moonSpot({ latitudeDeg: 10, longitudeDeg: -90 }, whole, same, whole, [], 0.05)).toEqual({ x: 0.75, y: 100 / 180 });
  });

  it("moves off a marker but stays deep in the night", () => {
    const sunAt = { latitudeDeg: 0, longitudeDeg: -90 };
    const spot = moonSpot(sunAt, whole, same, whole, [{ x: 0.75, y: 0.5 }], 0.1)!;
    expect(Math.hypot(spot.x - 0.75, spot.y - 0.5)).toBeGreaterThanOrEqual(0.1);
    expect(sunElevation(sunAt, { latitudeDeg: 90 - spot.y * 180, longitudeDeg: spot.x * 360 - 180 })).toBeLessThan(-60);
  });

  it("stays inside the bounds, and gives up when only day shows", () => {
    const sunAt = { latitudeDeg: 0, longitudeDeg: 0 };
    const view = { x0: 0.3, y0: 0.3, x1: 0.7, y1: 0.7 };
    expect(moonSpot(sunAt, view, same, view, [], 0.05)).toBeNull();
    const edgeView = { x0: 0.7, y0: 0.2, x1: 0.85, y1: 0.8 };
    const spot = moonSpot(sunAt, edgeView, same, edgeView, [], 0.05)!;
    expect(spot.x).toBeCloseTo(0.85, 9);
  });
});

describe("daylight at touchdown", () => {
  const bodies = [sun, body("Kerbin", circle("Sun", 1000, 0))];
  const at = (longitudeDeg: number, dt = 0) => daylightAt(bodies, "Kerbin", { latitudeDeg: 0, longitudeDeg }, dt)!;

  it("is night opposite the sun until the turn brings it a quarter round", () => {
    const light = at(0);
    expect(light.day).toBe(false);
    expect(light.change).toBeCloseTo(250, 3);
  });

  it("sets soon east of the subsolar point, as the sun moves west", () => {
    const evening = at(-100);
    expect(evening.day).toBe(true);
    expect(evening.change).toBeCloseTo((10 / 360) * 1000, 3);
    const morning = at(100);
    expect(morning.day).toBe(true);
    expect(morning.change).toBeCloseTo((170 / 360) * 1000, 3);
  });

  it("looks ahead from the touchdown time, not from now", () => {
    const later = at(0, 300);
    expect(later.day).toBe(true);
    expect(later.change).toBeCloseTo(450, 3);
  });

  it("has nothing to say on the star", () => {
    expect(daylightAt(bodies, "Sun", { latitudeDeg: 0, longitudeDeg: 0 }, 0)).toBeNull();
  });
});
