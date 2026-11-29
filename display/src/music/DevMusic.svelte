<script lang="ts">
  import { onMount, untrack } from "svelte";
  import type { Missions } from "../protocol.gen.ts";
  import { createGenerativeMusic } from "./generator.ts";
  import { MUSIC_KEY, moodOf, parseMusicSettings, swells, type MusicSettings } from "./music.ts";

  let { missions }: { missions: Missions | null } = $props();

  function load(): MusicSettings {
    try {
      return parseMusicSettings(localStorage.getItem(MUSIC_KEY));
    } catch {
      return parseMusicSettings(null);
    }
  }

  const saved = load();
  const music = createGenerativeMusic();
  music.setVolume(saved.volume);
  /** Wanted on from last time, waiting for the first click on the page: browsers open audio only after one. */
  let armed = $state(saved.on);
  let playing = $state(false);
  let volume = $state(saved.volume);
  let level = $state(0);
  let swellCount = $state(0);
  let previous: Missions | null = null;

  const mood = $derived(moodOf(missions));

  $effect(() => music.setMood(mood));

  $effect(() => {
    if (missions && swells(previous, missions)) {
      music.swell();
      swellCount = untrack(() => swellCount) + 1;
    }
    previous = missions;
  });

  $effect(() => {
    if (!playing) {
      level = 0;
      return;
    }
    const meter = setInterval(() => (level = music.level()), 200);
    return () => clearInterval(meter);
  });

  function save(): void {
    try {
      localStorage.setItem(MUSIC_KEY, JSON.stringify({ on: playing || armed, volume }));
    } catch {
      return;
    }
  }

  function setPlaying(next: boolean): void {
    armed = false;
    playing = next;
    if (next) {
      music.play();
    } else {
      music.stop();
    }
    save();
  }

  onMount(() => {
    const wake = (event: PointerEvent) => {
      if (armed && !(event.target instanceof Element && event.target.closest("[data-music-toggle]"))) {
        setPlaying(true);
      }
    };
    window.addEventListener("pointerdown", wake, { capture: true });
    return () => {
      window.removeEventListener("pointerdown", wake, { capture: true });
      music.stop();
    };
  });
</script>

<div class="music" role="group" aria-label="Music (dev build)" data-music={playing ? "on" : armed ? "armed" : "off"} data-music-mood={mood} data-music-swells={swellCount}>
  <button type="button" aria-pressed={playing} data-music-toggle onclick={() => setPlaying(!playing)}>
    MUSIC {playing ? "ON" : armed ? "· CLICK" : "OFF"}
  </button>
  <input
    type="range"
    aria-label="Music volume"
    data-music-volume
    min="0"
    max="1"
    step="0.05"
    bind:value={volume}
    oninput={() => music.setVolume(volume)}
    onchange={save}
  />
  <span class="meter" aria-hidden="true" data-music-level={level.toFixed(2)} style:--level={level}></span>
  {#if playing}<span class="mood">{mood === "tension" ? "TENSION" : "CALM"}</span>{/if}
</div>

<style>
  .music {
    display: inline-flex;
    align-items: center;
    gap: 0.4rem;
    font-family: var(--font-ui);
    font-size: 0.8rem;
    letter-spacing: 0.1em;
  }

  button {
    border: 1px solid var(--rule);
    background: none;
    color: inherit;
    font: inherit;
    letter-spacing: inherit;
    cursor: pointer;
  }

  button[aria-pressed="true"] {
    border-color: currentColor;
  }

  input[type="range"] {
    width: 4.5rem;
    accent-color: #c9c6c2;
  }

  .meter {
    width: 2.5rem;
    height: 0.35rem;
    border: 1px solid var(--rule);
    background: linear-gradient(to right, currentColor calc(var(--level, 0) * 100%), transparent 0);
  }

  .mood {
    opacity: 0.7;
  }
</style>
