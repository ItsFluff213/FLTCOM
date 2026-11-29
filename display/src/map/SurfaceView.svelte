<script lang="ts">
  import { MOON_PATH, moonSpot, nightOutline, subsolarPoint, sunElevation } from "../briefing/daylight.ts";
  import { formatSpot, fromPoint, markersOn, spotUnder, toPoint } from "../briefing/surfaceMap.ts";
  import { artUrl } from "../lib/connection.ts";
  import { vesselPosition } from "../lib/kepler.ts";
  import type { Body, Fleet, ReliefTileKey, Vessel } from "../protocol.gen.ts";
  import { linkColor, resolveLinks } from "./comms.ts";
  import {
    BASE_LEVEL,
    centreOn,
    clampView,
    covered,
    detailLevel,
    fromScreen,
    HOME_VIEW,
    labelled,
    landedOn,
    mapWidth,
    panBy,
    shadeTile,
    tileKey,
    tileRect,
    tilesIn,
    tilesToRequest,
    toScreen,
    visibleRect,
    wrapSegment,
    zoomAt,
    type Coverage,
    type DecodedTile,
    type MapPoint,
    type SurfaceStore,
    type SurfaceViewState,
  } from "./surfaceView.ts";

  interface Props {
    fleet: Fleet;
    body: Body;
    selectedId: number | null;
    /** Draw CommNet links. */
    comms: boolean;
    store: SurfaceStore;
    /** Changes whenever the store gets a tile or coverage. */
    version: number;
    onrequest: (body: string, tiles: ReliefTileKey[]) => void;
    onselect: (vesselId: number) => void;
  }

  let { fleet, body, selectedId, comms, store, version, onrequest, onselect }: Props = $props();

  const DEG = 180 / Math.PI;
  const REQUEST_EVERY_MS = 10_000;
  const TILE_CACHE = 400;
  const ICONS: Partial<Record<Vessel["vesselType"], string>> = {
    base: "M1 6 L6 1 L11 6 V11 H1 Z",
    rover: "M1 3 H11 V8 H1 Z M3 10.5 m-1.5 0 a1.5 1.5 0 1 0 3 0 a1.5 1.5 0 1 0 -3 0 M9 10.5 m-1.5 0 a1.5 1.5 0 1 0 3 0 a1.5 1.5 0 1 0 -3 0",
    lander: "M6 1 L10 7 H2 Z M3.5 7 L1.5 11 M8.5 7 L10.5 11",
    eva: "M6 1.5 m-2 0 a2 2 0 1 0 4 0 a2 2 0 1 0 -4 0 M3 11 L6 5.5 L9 11",
    flag: "M2 1 V11 M2 1.5 H10 L8 4 L10 6.5 H2",
  };
  const DIAMOND = "M6 1 L11 6 L6 11 L1 6 Z";
  const TYPE_LABEL: Partial<Record<Vessel["vesselType"], string>> = { base: "BASE", rover: "ROVER", lander: "LANDER", eva: "EVA", flag: "FLAG", ship: "SHIP", probe: "PROBE", station: "STATION", plane: "PLANE" };

  let box: HTMLDivElement;
  let canvas: HTMLCanvasElement;
  let size = $state({ width: 800, height: 400 });
  let view = $state<SurfaceViewState>(HOME_VIEW);
  let cursor = $state<MapPoint | null>(null);
  let hovered = $state<string | null>(null);
  let texture = $state.raw<HTMLImageElement | null>(null);
  let dragged = false;

  const landed = $derived(landedOn(fleet.vessels, body.name));
  const overhead = $derived(
    fleet.vessels.flatMap((vessel) => {
      const location = vessel.location;
      if (location.kind !== "orbit" || location.orbit.referenceBody !== body.name || ["debris", "spaceObject", "droppedPart"].includes(vessel.vesselType)) {
        return [];
      }
      const spot = spotUnder(vesselPosition(location.orbit), body, 0);
      return [{ vessel, point: toPoint(spot.latitudeDeg, spot.longitudeDeg) }];
    }),
  );
  const stations = $derived((fleet.comms?.stations ?? []).filter((station) => station.body === body.name).map((station) => ({ station, point: toPoint(station.latitude * DEG, station.longitude * DEG) })));
  const sites = $derived(markersOn(fleet.markers?.items ?? [], body.name).filter((marker) => marker.kind !== "vessel"));
  const links = $derived.by(() => {
    const points = new Map<number, MapPoint>([...landed, ...overhead].map((entry) => [entry.vessel.id, entry.point]));
    const byStation = new Map(stations.map((entry) => [entry.station.id, entry.point]));
    return resolveLinks<MapPoint>(comms ? fleet.comms : null, (id) => points.get(id) ?? null, (station) => byStation.get(station.id) ?? null);
  });
  const selectedHere = $derived([...landed, ...overhead].find((entry) => entry.vessel.id === selectedId) ?? null);
  /** Craft names win over ground station names, and the selected craft's over both. */
  const named = $derived(
    labelled(
      [...landed.map(({ vessel, point }) => ({ id: `vessel:${vessel.id}`, at: screen(point) })), ...stations.map(({ station, point }) => ({ id: station.id, at: screen(point) }))],
      selectedId === null ? null : `vessel:${selectedId}`,
    ),
  );
  const coverage = $derived.by((): Coverage | null => {
    void version;
    return fleet.scanSat ? (store.coverageOf(body.name) ?? null) : null;
  });
  /** Without SCANsat the relief shows everywhere; with it, only where altimetry mapped, and not at all on an unscanned body. */
  const relief = $derived<"full" | "masked" | "none">(!fleet.scanSat ? "full" : coverage && coverage.fraction > 0 ? "masked" : "none");
  const altitude = $derived.by(() => {
    void version;
    return cursor && relief !== "none" && (!coverage || covered(coverage, cursor)) ? store.altitudeAt(body.name, cursor) : null;
  });
  const sun = $derived(subsolarPoint(fleet.bodies, body.name));
  /** The moon icon stays inside the view, clear of the zoom buttons, the readout and every marker. */
  const moon = $derived.by(() => {
    if (!sun) {
      return null;
    }
    const avoid = [...landed, ...overhead, ...stations].map((entry) => screen(entry.point)).concat(sites.map((site) => screen(toPoint(site.latitudeDeg, site.longitudeDeg))));
    const spot = moonSpot(sun, visibleRect(view, size), screen, { x0: 24, y0: 52, x1: size.width - 24, y1: size.height - 40 }, avoid, 28);
    return spot ? screen(spot) : null;
  });
  // The fleet sends a new body object every update, so effects key on its name and texture, not on the object.
  const bodyName = $derived(body.name);
  const texturePath = $derived(body.texture);

  // A new body opens on the whole map, with its own texture.
  $effect(() => {
    void bodyName;
    view = HOME_VIEW;
    shaded.clear();
  });

  $effect(() => {
    const path = texturePath;
    texture = null;
    if (!path) {
      return;
    }
    const image = new Image();
    image.crossOrigin = "anonymous";
    image.onload = () => (texture = image);
    image.src = artUrl(path, location);
    return () => {
      image.onload = null;
    };
  });

  $effect(() => {
    const observer = new ResizeObserver(([entry]) => {
      size = { width: Math.max(120, Math.floor(entry!.contentRect.width)), height: Math.max(80, Math.floor(entry!.contentRect.height)) };
      view = clampView(view, size);
    });
    observer.observe(box);
    return () => observer.disconnect();
  });

  // Ask for the tiles in view once the view settles, and again every few seconds in case the game was busy.
  $effect(() => {
    const name = bodyName;
    // With nothing mapped there is no relief to show, but the empty request still brings SCANsat's coverage.
    const tiles = relief === "none" ? [] : tilesToRequest(view, size);
    const send = () => onrequest(name, tiles);
    const soon = setTimeout(send, 200);
    const again = setInterval(send, REQUEST_EVERY_MS);
    return () => {
      clearTimeout(soon);
      clearInterval(again);
    };
  });

  /** Shaded tiles, newest last, so the oldest go first past TILE_CACHE. */
  const shaded = new Map<string, HTMLCanvasElement>();
  /** The coverage the cached tiles were masked with; new coverage reshades them. */
  let shadedFor: Coverage | null = null;

  function shadedTile(tile: DecodedTile, mask: Coverage | null): HTMLCanvasElement {
    if (shadedFor !== mask) {
      shaded.clear();
      shadedFor = mask;
    }
    const key = tileKey(tile.body, tile.level, tile.x, tile.y);
    const known = shaded.get(key);
    if (known && known.dataset.source === sourceOf(tile)) {
      return known;
    }
    const out = document.createElement("canvas");
    out.width = tile.width;
    out.height = tile.height;
    const pixels = shadeTile(tile, body.radius, body.highestTerrainAltitude, body.atmosphereHeight > 0, mask);
    out.getContext("2d")!.putImageData(new ImageData(pixels as Uint8ClampedArray<ArrayBuffer>, tile.width, tile.height), 0, 0);
    out.dataset.source = sourceOf(tile);
    shaded.delete(key);
    shaded.set(key, out);
    while (shaded.size > TILE_CACHE) {
      shaded.delete(shaded.keys().next().value!);
    }
    return out;
  }

  /** A re-sent tile replaces the cached one; its size and first and last heights tell them apart. */
  const sourceOf = (tile: DecodedTile) => `${tile.heights.length}:${tile.heights[0]}:${tile.heights[tile.heights.length - 1]}`;

  /** Darkens the cells SCANsat has not mapped, one pixel per degree cell, stretched over the map. */
  function maskOf(mask: Coverage): HTMLCanvasElement {
    const out = document.createElement("canvas");
    out.width = mask.width;
    out.height = mask.height;
    const context = out.getContext("2d")!;
    const pixels = context.createImageData(mask.width, mask.height);
    for (let row = 0; row < mask.height; row++) {
      for (let column = 0; column < mask.width; column++) {
        if (!covered(mask, { x: (column + 0.5) / mask.width, y: (row + 0.5) / mask.height })) {
          pixels.data[4 * (row * mask.width + column) + 3] = 170;
        }
      }
    }
    context.putImageData(pixels, 0, 0);
    return out;
  }

  let maskCanvas: { coverage: Coverage; canvas: HTMLCanvasElement } | null = null;

  function gridStep(zoom: number): number {
    return zoom >= 12 ? 5 : zoom >= 4 ? 10 : 30;
  }

  function draw(): void {
    const ratio = Math.min(2, window.devicePixelRatio || 1);
    const { width, height } = size;
    if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
      canvas.width = Math.round(width * ratio);
      canvas.height = Math.round(height * ratio);
    }
    const context = canvas.getContext("2d");
    if (!context) {
      return;
    }
    context.setTransform(ratio, 0, 0, ratio, 0, 0);
    context.fillStyle = "#0c0a0a";
    context.fillRect(0, 0, width, height);
    const corner = toScreen(view, size, { x: 0, y: 0 });
    const w = mapWidth(view, size);
    const place = (rect: { x0: number; y0: number; x1: number; y1: number }) => {
      const a = toScreen(view, size, { x: rect.x0, y: rect.y0 });
      const b = toScreen(view, size, { x: rect.x1, y: rect.y1 });
      return [Math.floor(a.x), Math.floor(a.y), Math.ceil(b.x) - Math.floor(a.x), Math.ceil(b.y) - Math.floor(a.y)] as const;
    };

    if (texture) {
      context.filter = "saturate(0.55) brightness(0.8)";
      context.drawImage(texture, corner.x, corner.y, w, w / 2);
      context.filter = "none";
    } else {
      context.fillStyle = body.color;
      context.globalAlpha = 0.22;
      context.fillRect(corner.x, corner.y, w, w / 2);
      context.globalAlpha = 1;
    }

    if (relief !== "none") {
      const mask = relief === "masked" ? coverage : null;
      const rect = visibleRect(view, size);
      const finest = detailLevel(view, size);
      for (let level = BASE_LEVEL; level <= finest; level++) {
        for (const key of tilesIn(level, rect)) {
          const tile = store.tile(body.name, level, key.x, key.y);
          if (tile) {
            context.drawImage(shadedTile(tile, mask), ...place(tileRect(level, key.x, key.y)));
          }
        }
      }
    }
    if (relief === "masked" && coverage) {
      if (maskCanvas?.coverage !== coverage) {
        maskCanvas = { coverage, canvas: maskOf(coverage) };
      }
      context.imageSmoothingEnabled = false;
      context.drawImage(maskCanvas.canvas, corner.x, corner.y, w, w / 2);
      context.imageSmoothingEnabled = true;
    }

    const visible = visibleRect(view, size);
    const night = sun ? nightOutline(sun, visible.x0, visible.x1, 241) : null;
    const trace = (points: readonly MapPoint[]) => {
      context.beginPath();
      points.forEach((point, index) => {
        const at = toScreen(view, size, point);
        if (index === 0) {
          context.moveTo(at.x, at.y);
        } else {
          context.lineTo(at.x, at.y);
        }
      });
    };
    if (night) {
      trace(night.area);
      context.fillStyle = "rgba(2, 4, 14, 0.5)";
      context.fill();
    }

    context.strokeStyle = "rgba(232, 230, 227, 0.16)";
    context.lineWidth = 1;
    context.beginPath();
    const step = gridStep(view.zoom);
    for (let latitude = -90 + step; latitude < 90; latitude += step) {
      const y = Math.round(toScreen(view, size, { x: 0, y: (90 - latitude) / 180 }).y) + 0.5;
      context.moveTo(Math.max(0, corner.x), y);
      context.lineTo(Math.min(width, corner.x + w), y);
    }
    for (let longitude = -180 + step; longitude < 180; longitude += step) {
      const x = Math.round(toScreen(view, size, { x: (longitude + 180) / 360, y: 0 }).x) + 0.5;
      context.moveTo(x, Math.max(0, corner.y));
      context.lineTo(x, Math.min(height, corner.y + w / 2));
    }
    context.stroke();

    if (night) {
      trace(night.edge);
      context.strokeStyle = "rgba(232, 230, 227, 0.7)";
      context.stroke();
    }
  }

  let frame = 0;
  $effect(() => {
    void [view, size, version, texture, relief, coverage, body, sun];
    cancelAnimationFrame(frame);
    frame = requestAnimationFrame(draw);
    return () => cancelAnimationFrame(frame);
  });

  // Wheel zoom needs a listener that may cancel the page scroll.
  $effect(() => {
    const wheel = (event: WheelEvent) => {
      event.preventDefault();
      const box = canvas.getBoundingClientRect();
      view = zoomAt(view, size, Math.exp(-event.deltaY * (event.deltaMode === 1 ? 0.05 : 0.0015)), { x: event.clientX - box.left, y: event.clientY - box.top });
    };
    box.addEventListener("wheel", wheel, { passive: false });
    return () => box.removeEventListener("wheel", wheel);
  });

  const pointers = new Map<number, MapPoint>();
  let travelled = 0;

  function local(event: PointerEvent | MouseEvent): MapPoint {
    const rect = box.getBoundingClientRect();
    return { x: event.clientX - rect.left, y: event.clientY - rect.top };
  }

  function down(event: PointerEvent) {
    pointers.set(event.pointerId, local(event));
    travelled = 0;
    dragged = false;
    box.setPointerCapture?.(event.pointerId);
  }

  function move(event: PointerEvent) {
    const now = local(event);
    const before = pointers.get(event.pointerId);
    if (!before) {
      const map = fromScreen(view, size, now);
      cursor = map.x >= 0 && map.x <= 1 && map.y >= 0 && map.y <= 1 ? map : null;
      return;
    }
    if (pointers.size === 1) {
      travelled += Math.hypot(now.x - before.x, now.y - before.y);
      dragged ||= travelled > 4;
      view = panBy(view, size, now.x - before.x, now.y - before.y);
    } else if (pointers.size === 2) {
      const [other] = [...pointers].filter(([id]) => id !== event.pointerId).map(([, point]) => point);
      const oldMid = { x: (before.x + other!.x) / 2, y: (before.y + other!.y) / 2 };
      const newMid = { x: (now.x + other!.x) / 2, y: (now.y + other!.y) / 2 };
      const factor = Math.hypot(now.x - other!.x, now.y - other!.y) / Math.max(1, Math.hypot(before.x - other!.x, before.y - other!.y));
      view = panBy(zoomAt(view, size, factor, oldMid), size, newMid.x - oldMid.x, newMid.y - oldMid.y);
      dragged = true;
    }
    pointers.set(event.pointerId, now);
  }

  function up(event: PointerEvent) {
    pointers.delete(event.pointerId);
  }

  function key(event: KeyboardEvent) {
    const middle = { x: size.width / 2, y: size.height / 2 };
    const steps: Record<string, () => SurfaceViewState> = {
      "+": () => zoomAt(view, size, 1.5, middle),
      "=": () => zoomAt(view, size, 1.5, middle),
      "-": () => zoomAt(view, size, 1 / 1.5, middle),
      "0": () => HOME_VIEW,
      ArrowLeft: () => panBy(view, size, 80, 0),
      ArrowRight: () => panBy(view, size, -80, 0),
      ArrowUp: () => panBy(view, size, 0, 80),
      ArrowDown: () => panBy(view, size, 0, -80),
    };
    const step = steps[event.key];
    if (step) {
      event.preventDefault();
      view = step();
    }
  }

  function choose(vessel: Vessel) {
    if (!dragged) {
      onselect(vessel.id);
    }
  }

  const screen = (point: MapPoint) => toScreen(view, size, point);
  const onScreen = (point: MapPoint) => {
    const at = screen(point);
    return at.x > -40 && at.x < size.width + 40 && at.y > -40 && at.y < size.height + 40;
  };
  const spotOf = (point: MapPoint) => formatSpot(90 - point.y * 180, point.x * 360 - 180);
</script>

<section class="surface-view" aria-label="Surface of {body.name}" data-surface-view={body.name} data-relief={relief} data-subsolar={sun ? `${sun.latitudeDeg.toFixed(2)},${sun.longitudeDeg.toFixed(2)}` : undefined}>
  <!-- svelte-ignore a11y_no_noninteractive_tabindex, a11y_no_noninteractive_element_interactions (a pan-and-zoom surface; every craft on it is a button) -->
  <div
    class="stage"
    role="application"
    aria-label="Zoomable surface map. Drag to pan, wheel or pinch to zoom, plus and minus keys to zoom, 0 to reset."
    tabindex="0"
    bind:this={box}
    onpointerdown={down}
    onpointermove={move}
    onpointerup={up}
    onpointercancel={up}
    onpointerleave={() => (cursor = null)}
    ondblclick={(event) => (view = zoomAt(view, size, 2, local(event)))}
    onkeydown={key}
  >
    <canvas bind:this={canvas} style:width="{size.width}px" style:height="{size.height}px"></canvas>
    <svg class="links" viewBox="0 0 {size.width} {size.height}" aria-hidden="true">
      {#each links as link (link.id)}
        {#each wrapSegment(link.from, link.to) as [a, b], index (index)}
          {@const from = screen(a)}
          {@const to = screen(b)}
          <line x1={from.x} y1={from.y} x2={to.x} y2={to.y} stroke={linkColor(link.strength)} data-surface-link={link.id} />
        {/each}
      {/each}
    </svg>
    {#if moon}
      <span class="moon" style:left="{moon.x}px" style:top="{moon.y}px" title="Night side" data-surface-moon><svg viewBox="0 0 12 12" aria-hidden="true"><path d={MOON_PATH} /></svg></span>
    {/if}
    {#each sites as site (site.id)}
      {@const point = toPoint(site.latitudeDeg, site.longitudeDeg)}
      {#if onScreen(point)}
        {@const at = screen(point)}
        <span class="site {site.kind}" style:left="{at.x}px" style:top="{at.y}px" title="{site.name} · {formatSpot(site.latitudeDeg, site.longitudeDeg)}"></span>
      {/if}
    {/each}
    {#each stations as { station, point } (station.id)}
      {#if onScreen(point)}
        {@const at = screen(point)}
        <span class="station" style:left="{at.x}px" style:top="{at.y}px" data-surface-station={station.id}>
          <svg viewBox="0 0 12 12" aria-hidden="true"><path d="M6 11 V6 M2 2 Q6 9 10 2" /></svg>
          {#if named.has(station.id)}<span class="name">{station.name.toUpperCase()}</span>{/if}
        </span>
      {/if}
    {/each}
    {#each overhead as { vessel, point } (vessel.id)}
      {#if onScreen(point)}
        {@const at = screen(point)}
        <button
          type="button"
          class="overhead"
          class:selected={vessel.id === selectedId}
          style:left="{at.x}px"
          style:top="{at.y}px"
          aria-label="{vessel.name} overhead, {spotOf(point)}"
          title="{vessel.name.toUpperCase()} · OVERHEAD"
          data-surface-overhead={vessel.id}
          onclick={() => choose(vessel)}
        ></button>
      {/if}
    {/each}
    {#each landed as { vessel, point } (vessel.id)}
      {#if onScreen(point)}
        {@const at = screen(point)}
        {@const id = `vessel:${vessel.id}`}
        <button
          type="button"
          class="craft"
          class:selected={vessel.id === selectedId}
          class:lost={vessel.comms === "los"}
          style:left="{at.x}px"
          style:top="{at.y}px"
          aria-label="{TYPE_LABEL[vessel.vesselType] ?? 'CRAFT'} {vessel.name}, {spotOf(point)}"
          data-surface-vessel={vessel.id}
          onclick={() => choose(vessel)}
          onmouseenter={() => (hovered = id)}
          onmouseleave={() => (hovered = null)}
          onfocus={() => (hovered = id)}
          onblur={() => (hovered = null)}
        >
          <svg viewBox="0 0 12 12" aria-hidden="true"><path d={ICONS[vessel.vesselType] ?? DIAMOND} /></svg>
          {#if named.has(id) || hovered === id}
            <span class="name">{vessel.name.toUpperCase()}</span>
          {/if}
        </button>
      {/if}
    {/each}
  </div>
  <div class="tools">
    <button type="button" onclick={() => (view = zoomAt(view, size, 2, { x: size.width / 2, y: size.height / 2 }))} aria-label="Zoom in" data-surface-zoom="in">+</button>
    <button type="button" onclick={() => (view = zoomAt(view, size, 0.5, { x: size.width / 2, y: size.height / 2 }))} aria-label="Zoom out" data-surface-zoom="out">−</button>
    <button type="button" onclick={() => (view = HOME_VIEW)} data-surface-reset>RESET</button>
    {#if selectedHere}
      <button type="button" onclick={() => (view = centreOn(selectedHere.point, 16, size))} data-surface-find>FIND {selectedHere.vessel.name.toUpperCase()}</button>
    {/if}
  </div>
  <p class="readout" data-surface-readout>
    <span>{body.name.toUpperCase()} · ×{view.zoom < 10 ? view.zoom.toFixed(1) : Math.round(view.zoom)}</span>
    {#if fleet.scanSat}
      <span data-surface-scansat>SCANSAT {coverage ? `${Math.round(coverage.fraction * 100)}% MAPPED` : "…"}</span>
    {/if}
    {#if cursor}
      <span>{spotOf(cursor)}{altitude !== null ? ` · ${Math.round(altitude).toLocaleString("en-US")} M` : ""}{sun ? (sunElevation(sun, fromPoint(cursor.x, cursor.y)) > 0 ? " · DAY" : " · NIGHT") : ""}</span>
    {/if}
  </p>
</section>

<style>
  .surface-view {
    position: absolute;
    inset: 0;
    z-index: 0;
    background: var(--bg);
  }

  .stage {
    position: absolute;
    inset: 0;
    overflow: hidden;
    cursor: grab;
    touch-action: none;
    user-select: none;
  }

  .stage:active {
    cursor: grabbing;
  }

  .stage:focus-visible {
    outline: 1px solid var(--dim);
    outline-offset: -1px;
  }

  canvas,
  svg.links {
    position: absolute;
    inset: 0;
    display: block;
  }

  svg.links {
    width: 100%;
    height: 100%;
    pointer-events: none;
  }

  svg.links line {
    stroke-width: 1.5;
    stroke-opacity: 0.85;
    stroke-dasharray: 5 3;
  }

  .craft,
  .overhead,
  .station,
  .site,
  .moon {
    position: absolute;
    transform: translate(-50%, -50%);
  }

  .moon {
    width: 1rem;
    height: 1rem;
    color: var(--fg);
    opacity: 0.85;
    filter: drop-shadow(0 0 3px rgb(0 0 0 / 0.8));
    pointer-events: none;
  }

  .moon svg {
    display: block;
    width: 100%;
    height: 100%;
    fill: currentColor;
  }

  .craft {
    display: grid;
    place-items: center;
    width: 1.1rem;
    height: 1.1rem;
    min-height: 0;
    padding: 0;
    border: 0;
    background: none;
    color: var(--fg);
    cursor: pointer;
  }

  .craft svg,
  .station svg {
    width: 100%;
    height: 100%;
    overflow: visible;
  }

  .craft path {
    fill: color-mix(in srgb, currentColor 35%, transparent);
    stroke: currentColor;
    stroke-width: 1.2;
    stroke-linejoin: round;
  }

  .craft.lost {
    color: var(--alert);
  }

  .craft.selected {
    color: var(--role-selected);
    filter: drop-shadow(0 0 4px var(--role-selected));
  }

  .craft.selected::before {
    content: "";
    position: absolute;
    inset: -0.35rem;
    border: 1px solid var(--role-selected);
    border-radius: 50%;
  }

  .craft:hover,
  .craft:focus-visible {
    outline: 1px solid currentColor;
    outline-offset: 3px;
  }

  .name {
    position: absolute;
    left: calc(100% + 0.35rem);
    top: 50%;
    transform: translateY(-50%);
    color: inherit;
    font: 0.62rem var(--font-ui);
    letter-spacing: 0.12em;
    white-space: nowrap;
    text-shadow: 0 0 3px var(--bg), 0 0 6px var(--bg);
    pointer-events: none;
  }

  .overhead {
    width: 0.6rem;
    height: 0.6rem;
    min-height: 0;
    padding: 0;
    border: 1px solid var(--dim);
    border-radius: 50%;
    background: none;
    cursor: pointer;
  }

  .overhead.selected {
    border-color: var(--role-selected);
    box-shadow: 0 0 6px var(--role-selected);
  }

  .station {
    width: 0.9rem;
    height: 0.9rem;
    color: var(--role-operation);
    pointer-events: none;
  }

  .station path {
    fill: none;
    stroke: currentColor;
    stroke-width: 1.4;
  }

  .site {
    width: 0.45rem;
    height: 0.45rem;
    background: var(--dim);
    rotate: 45deg;
  }

  .site.flag {
    background: var(--fg);
  }

  .tools {
    position: absolute;
    top: 0.6rem;
    left: 50%;
    z-index: 1;
    display: flex;
    gap: 0.3rem;
    transform: translateX(-50%);
  }

  .tools button {
    min-width: 1.8rem;
    padding: 0.15rem 0.5rem;
    border: 1px solid var(--rule);
    background: color-mix(in srgb, var(--bg) 80%, transparent);
    color: var(--fg);
    font: 0.72rem var(--font-ui);
    letter-spacing: 0.14em;
    cursor: pointer;
  }

  .tools button:hover,
  .tools button:focus-visible {
    border-color: var(--dim);
  }

  .readout {
    position: absolute;
    bottom: 0.6rem;
    left: 50%;
    z-index: 1;
    display: flex;
    gap: 1rem;
    margin: 0;
    transform: translateX(-50%);
    color: var(--dim);
    font-size: 0.66rem;
    letter-spacing: 0.14em;
    white-space: nowrap;
    text-shadow: 0 0 4px var(--bg);
    pointer-events: none;
  }
</style>
