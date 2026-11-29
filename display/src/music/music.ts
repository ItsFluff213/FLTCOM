import { burnPhase, LIVE_STATES } from "../lib/missions.ts";
import type { Missions, OperationStatus } from "../protocol.gen.ts";

/** calm plays by default; tension plays while a burn fires or a descent flies. */
export type Mood = "calm" | "tension";

/** What the display asks of a music player. The generator implements it now; a player for recorded tracks can later. */
export interface Music {
  /** Start or fade back in. Call it from a click: browsers keep audio closed until one. */
  play(): void;
  /** Fade out and go quiet. */
  stop(): void;
  setMood(mood: Mood): void;
  /** A short resolving swell, for a touchdown or a finished burn. */
  swell(): void;
  /** 0 to 1. */
  setVolume(volume: number): void;
  /** Loudness of the output just now, 0 to 1, for the level meter. */
  level(): number;
}

/** A descent reading, once guidance has one, says more than the burn clock: on the ground the burn is over. */
const tense = (operation: OperationStatus, ut: number) =>
  operation.descent ? LIVE_STATES.includes(operation.state) && operation.descent.phase !== "landed" : burnPhase(operation, ut) === "burning";

export function moodOf(missions: Missions | null): Mood {
  return missions?.operations.some((operation) => tense(operation, missions.ut)) ? "tension" : "calm";
}

const ENDED_BADLY = ["hold", "missed", "aborted", "scrubbed"];

/** True when this update brings a touchdown or a burn that finished well. */
export function swells(prev: Missions | null, next: Missions): boolean {
  const before = new Map(prev?.operations.map((operation) => [operation.id, operation]));
  return next.operations.some((operation) => {
    const old = before.get(operation.id);
    if (!old) {
      return false;
    }
    const touchdown = operation.descent?.phase === "landed" && old.descent?.phase !== "landed";
    const burnDone = old.state === "executing" && !ENDED_BADLY.includes(operation.state) && (operation.state !== "executing" || operation.burnIndex > old.burnIndex);
    return touchdown || burnDone;
  });
}

export interface MusicSettings {
  on: boolean;
  volume: number;
}

export const MUSIC_KEY = "fltcom.music";
export const DEFAULT_MUSIC: MusicSettings = { on: false, volume: 0.5 };

export function parseMusicSettings(text: string | null): MusicSettings {
  try {
    const raw: unknown = JSON.parse(text ?? "null");
    const value = typeof raw === "object" && raw !== null ? (raw as Record<string, unknown>) : {};
    return {
      on: typeof value.on === "boolean" ? value.on : DEFAULT_MUSIC.on,
      volume: typeof value.volume === "number" && value.volume >= 0 && value.volume <= 1 ? value.volume : DEFAULT_MUSIC.volume,
    };
  } catch {
    return { ...DEFAULT_MUSIC };
  }
}
