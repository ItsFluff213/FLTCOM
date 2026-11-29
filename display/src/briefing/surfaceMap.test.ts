import { describe, expect, it } from "vitest";
import { vesselPosition } from "../lib/kepler.ts";
import { surfacePoint } from "../map/Scene.ts";
import type { Body, BurnPlan, Orbit, OrbitChangeRequest, SiteCheck, SurfaceMarker } from "../protocol.gen.ts";
import { checkFor, flatSpotPick, flatSpotText, isSteep, slopeText, formatSpot, fromPoint, groundTrack, markersOn, pickMarker, pickedSpot, SITE_DEGREES, spotUnder, toPoint, touchdownOf, type GroundTrack } from "./surfaceMap.ts";

const DEG = Math.PI / 180;
const marker = (id: string, kind: SurfaceMarker["kind"], body: string, latitudeDeg: number, longitudeDeg: number): SurfaceMarker => ({
  id,
  name: id,
  kind,
  body,
  latitude: latitudeDeg * DEG,
  longitude: longitudeDeg * DEG,
});

describe("surface map projection", () => {
  it("puts 180 W on the left edge, the prime meridian in the middle and the north pole on top", () => {
    expect(toPoint(0, -180)).toEqual({ x: 0, y: 0.5 });
    expect(toPoint(0, 0)).toEqual({ x: 0.5, y: 0.5 });
    expect(toPoint(90, 180)).toEqual({ x: 1, y: 0 });
    expect(toPoint(-90, 90)).toEqual({ x: 0.75, y: 1 });
  });

  it("reads back the coordinates under a click, to a hundredth of a degree", () => {
    const { x, y } = toPoint(8.4, 23.6);
    expect(fromPoint(x, y)).toEqual({ latitudeDeg: 8.4, longitudeDeg: 23.6 });
    expect(fromPoint(-0.2, 1.4)).toEqual({ latitudeDeg: -90, longitudeDeg: -180 });
  });
});

describe("markers", () => {
  const markers = [
    marker("site:launchPad", "site", "Kerbin", -0.09694444, -74.5575),
    marker("flag:1190", "flag", "Mun", 0.67, -38.9),
    marker("waypoint:a", "waypoint", "Mun", 8.4, 23.6),
  ];

  it("keeps only the markers on the body being landed on, in degrees", () => {
    const mun = markersOn(markers, "Mun");
    expect(mun.map((entry) => entry.id)).toEqual(["flag:1190", "waypoint:a"]);
    expect(mun[0].latitudeDeg).toBeCloseTo(0.67);
    expect(mun[0].longitudeDeg).toBeCloseTo(-38.9);
  });

  it("picks the launch pad as a site and any other marker as custom coordinates", () => {
    const [pad] = markersOn(markers, "Kerbin");
    expect(pickMarker(pad)).toEqual({ site: "launchPad", latitudeDeg: null, longitudeDeg: null });
    const [flag] = markersOn(markers, "Mun");
    expect(pickMarker(flag)).toEqual({ site: "custom", latitudeDeg: 0.67, longitudeDeg: -38.9 });
  });

  it("knows the spot of a site pick and waits for both typed coordinates", () => {
    expect(pickedSpot({ site: "runway", latitudeDeg: null, longitudeDeg: null })).toEqual({ latitudeDeg: -0.0493916, longitudeDeg: -74.60864 });
    expect(pickedSpot({ site: "custom", latitudeDeg: 3, longitudeDeg: null })).toBeNull();
    expect(pickedSpot({ site: "custom", latitudeDeg: 91, longitudeDeg: 0 })).toBeNull();
    expect(pickedSpot({ site: "custom", latitudeDeg: 3.2, longitudeDeg: -51.7 })).toEqual({ latitudeDeg: 3.2, longitudeDeg: -51.7 });
  });

  it("writes a spot the way the plugin's briefing does", () => {
    expect(formatSpot(3.2, -51.7)).toBe("3.20 N 51.70 W");
    expect(formatSpot(-14.2, 112.5)).toBe("14.20 S 112.50 E");
  });
});

describe("ground track", () => {
  const mun: Body = {
    name: "Mun",
    orbit: null,
    radius: 200_000,
    gravParameter: 6.5138398e10,
    sphereOfInfluence: 2_429_559,
    atmosphereHeight: 0,
    rotationPeriod: 138_984,
    rotationAngle: 0.7,
    highestTerrainAltitude: 7_061,
    color: "#888888",
    texture: null,
  };
  const orbit = (periapsisAltitude: number, apoapsisAltitude: number, inclinationDeg: number): Orbit => {
    const rp = mun.radius + periapsisAltitude;
    const ra = mun.radius + apoapsisAltitude;
    return { referenceBody: "Mun", semiMajorAxis: (rp + ra) / 2, eccentricity: (ra - rp) / (ra + rp), inclination: inclinationDeg * DEG, longitudeOfAscendingNode: 0.3, argumentOfPeriapsis: 1.1, meanAnomaly: 2 };
  };
  const latitudes = (track: GroundTrack) => track.lines.flat().map((point) => 90 - point.y * 180);

  it("reads back the spot the 3D map puts on the surface", () => {
    const spot = spotUnder(surfacePoint(mun, 12 * DEG, -40 * DEG), mun, 0);
    expect(spot.latitudeDeg).toBeCloseTo(12, 6);
    expect(spot.longitudeDeg).toBeCloseTo(-40, 6);
  });

  it("keeps an equatorial orbit on the equator and does not hit the ground", () => {
    const track = groundTrack(orbit(15_000, 15_000, 0), mun);
    expect(Math.max(...latitudes(track).map(Math.abs))).toBeLessThan(1e-6);
    expect(track.impact).toBeNull();
  });

  it("swings an inclined orbit as far north and south as its inclination", () => {
    const track = groundTrack(orbit(15_000, 15_000, 30), mun);
    expect(Math.max(...latitudes(track))).toBeCloseTo(30, 0);
    expect(Math.min(...latitudes(track))).toBeCloseTo(-30, 0);
    expect(track.lines.length).toBeGreaterThan(1);
  });

  it("stops at the surface and marks the impact when the periapsis is under ground", () => {
    const track = groundTrack(orbit(-50_000, 15_000, 0), mun);
    expect(track.impact).not.toBeNull();
    expect(track.lines.flat().length).toBeLessThan(3 * 180);
  });

  it("starts at the craft", () => {
    const o = orbit(15_000, 40_000, 20);
    const spot = spotUnder(vesselPosition(o), mun, 0);
    expect(groundTrack(o, mun).now).toEqual(toPoint(spot.latitudeDeg, spot.longitudeDeg));
  });
});

describe("site check", () => {
  const check = (patch: Partial<SiteCheck> = {}): SiteCheck => ({
    latitude: 6.33 * DEG,
    longitude: -78.17 * DEG,
    slope: 9 * DEG,
    limit: 6 * DEG,
    footprint: 20,
    searchRadius: 3000,
    flatSpot: { latitude: 6.3412345 * DEG, longitude: -78.1598765 * DEG, slope: 2.04 * DEG, distance: 750, bearing: 45 * DEG, room: 150, area: 36_000 },
    room: 4,
    area: 2_000,
    aimedAtFlatSpot: false,
    reason: "target slopes 9.0°",
    rule: "ground steeper than 6.0° is out",
    ...patch,
  });

  it("belongs to the pick only while the pick is still on the checked spot", () => {
    expect(checkFor({ site: "custom", latitudeDeg: 6.33, longitudeDeg: -78.17 }, check())).not.toBeNull();
    expect(checkFor({ site: "custom", latitudeDeg: 6.34, longitudeDeg: -78.17 }, check())).toBeNull();
    expect(checkFor({ site: "launchPad", latitudeDeg: null, longitudeDeg: null }, check())).toBeNull();
    expect(checkFor({ site: "custom", latitudeDeg: null, longitudeDeg: -78.17 }, check())).toBeNull();
    expect(checkFor({ site: "custom", latitudeDeg: 6.33, longitudeDeg: -78.17 }, null)).toBeNull();
  });

  it("is steep only above its limit", () => {
    expect(isSteep(check())).toBe(true);
    expect(isSteep(check({ slope: 6 * DEG }))).toBe(false);
  });

  it("turns the flat spot into a custom pick fine enough to stay on the flat ground, which then carries the next check", () => {
    const flat = check().flatSpot!;
    const pick = flatSpotPick(flat);
    expect(pick).toEqual({ site: "custom", latitudeDeg: 6.3412, longitudeDeg: -78.1599 });
    const next = check({ latitude: pick.latitudeDeg! * DEG, longitude: pick.longitudeDeg! * DEG, slope: 2 * DEG, flatSpot: null });
    expect(checkFor(pick, next)).toBe(next);
  });

  it("writes slope, distance and direction the way the map and briefing show them", () => {
    expect(slopeText(9 * DEG)).toBe("9.0°");
    expect(flatSpotText(check().flatSpot!)).toBe("750 M NE");
    expect(flatSpotText({ latitude: 0, longitude: 0, slope: 0, distance: 2250, bearing: -90 * DEG, room: 0, area: 0 })).toBe("2.3 KM W");
    expect(flatSpotText({ latitude: 0, longitude: 0, slope: 0, distance: 250, bearing: 350 * DEG, room: 0, area: 0 })).toBe("250 M N");
  });
});

describe("touchdown", () => {
  const change = (kind: OrbitChangeRequest["kind"], landing: OrbitChangeRequest["landing"]): OrbitChangeRequest => ({
    kind, altitude: null, periapsis: null, inclination: null, lan: null, body: null, targetVesselId: null, targetPortId: null, landing, autoSystems: null, endOfLife: null, override: null,
  });
  const burn = (nodeUt: number, startUt: number, duration: number): BurnPlan => ({ vesselId: 1, label: "", nodeUt, startUt, duration, prograde: 0, normal: 0, radial: 0, deltaV: 0, orbitAfter: null });
  const burns = [burn(1000, 990, 20), burn(1100, 1100, 480)];

  it("is the end of the descent burn, at the target", () => {
    expect(touchdownOf({ change: change("land", { site: "custom", latitude: 3.2 * DEG, longitude: -51.7 * DEG, exact: null }), burns })).toEqual({ ut: 1580, latitudeDeg: expect.closeTo(3.2, 9), longitudeDeg: expect.closeTo(-51.7, 9) });
    expect(touchdownOf({ change: change("land", { site: "launchPad", latitude: 0, longitude: 0, exact: null }), burns })).toEqual({ ut: 1580, ...SITE_DEGREES.launchPad });
  });

  it("is null for anything but a landing", () => {
    expect(touchdownOf({ change: change("circularize", null), burns })).toBeNull();
    expect(touchdownOf({ change: change("land", { site: "runway", latitude: 0, longitude: 0, exact: null }), burns: [] })).toBeNull();
  });
});
