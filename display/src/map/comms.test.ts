import { describe, expect, it } from "vitest";
import type { CommsNetwork } from "../protocol.gen.ts";
import { linkColor, resolveLinks } from "./comms.ts";

const network: CommsNetwork = {
  stations: [{ id: "station:KSC", name: "Kerbal Space Center", body: "Kerbin", latitude: 0, longitude: -1.3, altitude: 70 }],
  links: [
    { from: "station:KSC", to: "vessel:7", strength: 0.9 },
    { from: "vessel:7", to: "vessel:8", strength: 0.2 },
    { from: "station:Gone", to: "vessel:7", strength: 1 },
    { from: "vessel:x", to: "vessel:7", strength: 1 },
  ],
};

describe("comms links", () => {
  it("colours weak links red, middling yellow and strong green, clamping odd values", () => {
    expect(linkColor(0)).toBe("#ff4d4d");
    expect(linkColor(0.5)).toBe("#ffd84a");
    expect(linkColor(1)).toBe("#5ce08a");
    expect(linkColor(7)).toBe(linkColor(1));
    expect(linkColor(Number.NaN)).toBe(linkColor(0));
  });

  it("keeps the links whose both ends the map can draw", () => {
    const links = resolveLinks(
      network,
      (id) => (id === 7 ? "craft 7" : null),
      (station) => `dish ${station.name}`,
    );
    expect(links).toEqual([{ id: "station:KSC|vessel:7", strength: 0.9, from: "dish Kerbal Space Center", to: "craft 7" }]);
  });

  it("draws nothing without CommNet", () => {
    expect(resolveLinks(null, () => 1, () => 1)).toEqual([]);
  });
});
