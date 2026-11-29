<script lang="ts">
  import { artUrl } from "../lib/connection.ts";
  import type { Body, Orbit, SiteCheck, SurfaceMarker } from "../protocol.gen.ts";
  import { MOON_PATH, moonSpot, nightOutline, subsolarPoint, sunElevation } from "./daylight.ts";
  import { checkFor, flatSpotPick, flatSpotText, formatSpot, fromPoint, groundTrack, isSteep, markersOn, pickMarker, pickedSpot, slopeText, toPoint, type LandingPick, type MapMarker } from "./surfaceMap.ts";

  interface Props {
    body: Body;
    /** Every body of the snapshot, for where the sun stands over this one. */
    bodies: readonly Body[];
    markers: readonly SurfaceMarker[];
    pick: LandingPick;
    onpick: (pick: LandingPick) => void;
    orbit?: Orbit | null;
    /** The ground check from the last landing briefing; shown while the pick is still on the checked spot. */
    check?: SiteCheck | null;
  }

  let { body, bodies, markers, pick, onpick, orbit = null, check = null }: Props = $props();

  const KIND_LABEL: Record<SurfaceMarker["kind"], string> = {
    site: "KSC SITE",
    waypoint: "WAYPOINT",
    contract: "CONTRACT",
    flag: "FLAG",
    vessel: "LANDED CRAFT",
  };
  const LATITUDES = [-60, -30, 0, 30, 60];
  const LONGITUDES = [-150, -120, -90, -60, -30, 0, 30, 60, 90, 120, 150];

  let hovered = $state<MapMarker | null>(null);
  let cursor = $state<{ latitudeDeg: number; longitudeDeg: number } | null>(null);
  let imageFailed = $state(false);

  const shown = $derived(markersOn(markers, body.name));
  const kinds = $derived([...new Set(shown.map((marker) => marker.kind))]);
  const track = $derived(orbit && orbit.referenceBody === body.name ? groundTrack(orbit, body) : null);
  const spot = $derived(pickedSpot(pick));
  const spotPoint = $derived(spot ? toPoint(spot.latitudeDeg, spot.longitudeDeg) : null);
  const site = $derived(checkFor(pick, check));
  const steep = $derived(site !== null && isSteep(site));
  const flat = $derived(site?.flatSpot ?? null);
  const flatPoint = $derived(flat ? toPoint(flat.latitude * (180 / Math.PI), flat.longitude * (180 / Math.PI)) : null);
  const sun = $derived(subsolarPoint(bodies, body.name));
  const night = $derived(sun ? nightOutline(sun) : null);
  /** The moon icon keeps clear of everything drawn on the map; distances are in map heights, so x counts double. */
  const moon = $derived.by(() => {
    if (!sun) {
      return null;
    }
    const taken = [track?.now, track?.impact, spotPoint, flatPoint, ...shown.map((marker) => toPoint(marker.latitudeDeg, marker.longitudeDeg))];
    const avoid = taken.filter((point) => point != null).map((point) => ({ x: point.x * 2, y: point.y }));
    return moonSpot(sun, { x0: 0, y0: 0, x1: 1, y1: 1 }, (point) => ({ x: point.x * 2, y: point.y }), { x0: 0.08, y0: 0.08, x1: 1.92, y1: 0.92 }, avoid, 0.09);
  });
  const svgPoints = (points: readonly { x: number; y: number }[]) => points.map((point) => `${point.x * 360},${point.y * 180}`).join(" ");
  const texture = $derived(body.texture && !imageFailed ? artUrl(body.texture, location) : null);
  $effect(() => {
    void body.texture;
    imageFailed = false;
  });

  function pointOf(event: MouseEvent): { x: number; y: number } {
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    return { x: (event.clientX - box.left) / box.width, y: (event.clientY - box.top) / box.height };
  }

  function clickMap(event: MouseEvent) {
    const { x, y } = pointOf(event);
    onpick({ site: "custom", ...fromPoint(x, y) });
  }

  function moveOnMap(event: MouseEvent) {
    const { x, y } = pointOf(event);
    cursor = fromPoint(x, y);
  }

  const at = (point: { x: number; y: number }) => `left: ${point.x * 100}%; top: ${point.y * 100}%`;
</script>

<section class="surface panel" aria-label="Surface map" data-surface-map={body.name}>
  <header>
    <h3>SURFACE · {body.name.toUpperCase()}</h3>
    <p class="target" data-surface-target>
      {#if spot}
        TARGET <strong>{pick.site === "launchPad" ? "LAUNCH PAD" : pick.site === "runway" ? "RUNWAY" : formatSpot(spot.latitudeDeg, spot.longitudeDeg)}</strong>
      {:else}
        CLICK THE MAP TO PICK THE LANDING SPOT
      {/if}
      {#if site}
        · SLOPE <strong class:steep data-surface-slope={slopeText(site.slope)} data-steep={steep ? "" : undefined}>{slopeText(site.slope)}</strong>{steep ? ` OVER ${slopeText(site.limit)}` : ""}
        {#if steep && !flat}<span class="steep" data-surface-no-flat>· NOTHING FLAT WITHIN {(site.searchRadius / 1000).toFixed(0)} KM</span>{/if}
      {/if}
    </p>
    {#if flat && !site?.aimedAtFlatSpot}
      <button type="button" class="use-flat ctl" title="Pick the flat ground the briefing found, then brief again" data-surface-use-flat onclick={() => onpick(flatSpotPick(flat))}>
        USE FLAT SPOT · {flatSpotText(flat)} · {slopeText(flat.slope)}
      </button>
    {/if}
  </header>
  <div class="fit">
    <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
    <div class="map" style:--body-color={body.color} onclick={clickMap} onmousemove={moveOnMap} onmouseleave={() => (cursor = null)} data-surface-canvas data-subsolar={sun ? `${sun.latitudeDeg.toFixed(2)},${sun.longitudeDeg.toFixed(2)}` : undefined}>
      {#if texture}
        <img src={texture} alt="" draggable="false" crossorigin="anonymous" onerror={() => (imageFailed = true)} />
      {/if}
      <svg viewBox="0 0 360 180" preserveAspectRatio="none" aria-hidden="true">
        {#if night}
          <polygon class="night" points={svgPoints(night.area)} data-surface-night />
        {/if}
        {#each LATITUDES as latitude (latitude)}
          <line class:equator={latitude === 0} x1="0" x2="360" y1={90 - latitude} y2={90 - latitude} />
        {/each}
        {#each LONGITUDES as longitude (longitude)}
          <line class:equator={longitude === 0} x1={longitude + 180} x2={longitude + 180} y1="0" y2="180" />
        {/each}
        {#if night}
          <polyline class="terminator" points={svgPoints(night.edge)} data-surface-terminator />
        {/if}
        {#if track}
          {#each track.lines as line, index (index)}
            <polyline class="track" points={line.map((point) => `${point.x * 360},${point.y * 180}`).join(" ")} />
          {/each}
        {/if}
      </svg>
      {#each LATITUDES as latitude (latitude)}
        <span class="tick lat" style:top="{((90 - latitude) / 180) * 100}%">{latitude === 0 ? "0" : `${Math.abs(latitude)}${latitude < 0 ? "S" : "N"}`}</span>
      {/each}
      {#each LONGITUDES as longitude (longitude)}
        <span class="tick lon" style:left="{((longitude + 180) / 360) * 100}%">{longitude === 0 ? "0" : `${Math.abs(longitude)}${longitude < 0 ? "W" : "E"}`}</span>
      {/each}
      {#if moon}
        <span class="moon" style={at(moon)} title="Night side" data-surface-moon><svg viewBox="0 0 12 12" aria-hidden="true"><path d={MOON_PATH} /></svg></span>
      {/if}
      {#if track}
        <span class="craft" style={at(track.now)} data-surface-craft></span>
        {#if track.impact}
          <span class="impact" style={at(track.impact)} data-surface-impact>✕</span>
        {/if}
      {/if}
      {#if spotPoint}
        <div class="cross" style={at(spotPoint)} data-surface-crosshair>
          <span class="h"></span><span class="v"></span>
        </div>
      {/if}
      {#if flatPoint}
        <span class="flat-spot" style={at(flatPoint)} title="Flat spot" data-surface-flat-spot></span>
      {/if}
      {#each shown as marker (marker.id)}
        <button
          type="button"
          class="marker {marker.kind}"
          style={at(toPoint(marker.latitudeDeg, marker.longitudeDeg))}
          aria-label="{KIND_LABEL[marker.kind]} {marker.name}, {formatSpot(marker.latitudeDeg, marker.longitudeDeg)}"
          data-marker-id={marker.id}
          onclick={(event) => {
            event.stopPropagation();
            onpick(pickMarker(marker));
          }}
          onmouseenter={() => (hovered = marker)}
          onmouseleave={() => (hovered = null)}
          onfocus={() => (hovered = marker)}
          onblur={() => (hovered = null)}
        ></button>
      {/each}
      {#if hovered}
        {@const point = toPoint(hovered.latitudeDeg, hovered.longitudeDeg)}
        <div class="tip" class:left={point.x > 0.7} class:below={point.y < 0.2} style={at(point)} role="tooltip" data-surface-tip>
          <strong>{hovered.name.toUpperCase()}</strong>
          <span>{KIND_LABEL[hovered.kind]} · {formatSpot(hovered.latitudeDeg, hovered.longitudeDeg)}</span>
        </div>
      {/if}
    </div>
  </div>
  <footer>
    <ul class="legend">
      {#each kinds as kind (kind)}
        <li><span class="marker {kind} key"></span>{KIND_LABEL[kind]}</li>
      {/each}
      {#if track}
        <li data-surface-track><span class="track-key"></span>ORBIT TRACK{track.impact ? " · ✕ IMPACT" : ""}</li>
      {/if}
      {#if night}
        <li data-surface-night-key><svg class="moon-key" viewBox="0 0 12 12" aria-hidden="true"><path d={MOON_PATH} /></svg>NIGHT NOW</li>
      {/if}
      {#if kinds.length === 0 && !track}
        <li class="none">NO MARKERS ON {body.name.toUpperCase()}</li>
      {/if}
    </ul>
    <span class="cursor" data-surface-cursor>{cursor ? `${formatSpot(cursor.latitudeDeg, cursor.longitudeDeg)}${sun ? (sunElevation(sun, cursor) > 0 ? " · DAY" : " · NIGHT") : ""}` : ""}</span>
  </footer>
</section>

<style>
  .surface {
    position: absolute;
    inset: 0;
    z-index: 2;
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    padding: 0.6rem 0.8rem;
    background: var(--bg);
  }

  header,
  footer {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    justify-content: space-between;
    gap: 0.25rem 1rem;
  }

  h3 {
    margin: 0;
    padding-left: 0.45rem;
    border-left: 2px solid var(--fg);
    font: 0.8rem var(--font-ui);
    letter-spacing: 0.32em;
  }

  .target {
    margin: 0;
    color: var(--dim);
    font-size: 0.72rem;
    letter-spacing: 0.18em;
  }

  .target strong {
    color: var(--role-planned);
    font-weight: normal;
  }

  .target .steep {
    color: #ffd84a;
  }

  .use-flat {
    padding: 0.2rem 0.6rem;
    border: 1px solid #ffd84a;
    color: #ffd84a;
    background: transparent;
    font: 0.68rem var(--font-ui);
    letter-spacing: 0.16em;
    cursor: pointer;
  }

  .use-flat:hover,
  .use-flat:focus-visible {
    background: color-mix(in srgb, #ffd84a 18%, transparent);
  }

  .flat-spot {
    position: absolute;
    width: 0.8rem;
    height: 0.8rem;
    margin: -0.4rem 0 0 -0.4rem;
    border: 2px dashed #ffd84a;
    border-radius: 50%;
    pointer-events: none;
  }

  .fit {
    flex: 1;
    min-height: 0;
    display: grid;
    place-items: center;
    container-type: size;
  }

  .map {
    position: relative;
    width: min(100cqw, 200cqh);
    aspect-ratio: 2 / 1;
    overflow: hidden;
    border: 1px solid var(--rule);
    background: color-mix(in srgb, var(--body-color) 22%, var(--bg));
    cursor: crosshair;
  }

  img,
  svg {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    pointer-events: none;
    user-select: none;
  }

  img {
    object-fit: fill;
    filter: saturate(0.55) brightness(0.8);
  }

  line {
    stroke: var(--fg);
    stroke-opacity: 0.18;
    stroke-width: 1;
    vector-effect: non-scaling-stroke;
  }

  polygon.night {
    fill: rgb(2 4 14);
    fill-opacity: 0.5;
  }

  polyline.terminator {
    fill: none;
    stroke: var(--fg);
    stroke-width: 1;
    stroke-opacity: 0.7;
    vector-effect: non-scaling-stroke;
  }

  .moon {
    position: absolute;
    width: 0.9rem;
    height: 0.9rem;
    transform: translate(-50%, -50%);
    color: var(--fg);
    opacity: 0.85;
    filter: drop-shadow(0 0 3px rgb(0 0 0 / 0.8));
    pointer-events: none;
  }

  .moon svg,
  .moon-key {
    position: static;
    display: block;
    width: 100%;
    height: 100%;
    fill: currentColor;
  }

  .moon-key {
    width: 0.7rem;
    height: 0.7rem;
    color: var(--fg);
  }

  polyline.track {
    fill: none;
    stroke: var(--role-selected);
    stroke-width: 1.5;
    stroke-opacity: 0.85;
    vector-effect: non-scaling-stroke;
  }

  .craft {
    position: absolute;
    width: 0.55rem;
    height: 0.55rem;
    margin: -0.275rem 0 0 -0.275rem;
    border-radius: 50%;
    background: var(--role-selected);
    box-shadow: 0 0 6px var(--role-selected);
    pointer-events: none;
  }

  .impact {
    position: absolute;
    transform: translate(-50%, -50%);
    color: #ff5a4a;
    font-size: 0.9rem;
    font-weight: bold;
    text-shadow: 0 0 4px #000;
    pointer-events: none;
  }

  .track-key {
    display: inline-block;
    width: 1rem;
    height: 2px;
    margin-right: 0.35rem;
    vertical-align: middle;
    background: var(--role-selected);
  }

  line.equator {
    stroke-opacity: 0.4;
  }

  .tick {
    position: absolute;
    padding: 0 0.15rem;
    color: var(--dim);
    background: color-mix(in srgb, var(--bg) 75%, transparent);
    font-size: 0.6rem;
    letter-spacing: 0.08em;
    pointer-events: none;
  }

  .tick.lat {
    left: 0.2rem;
    transform: translateY(-110%);
  }

  .tick.lon {
    bottom: 0.15rem;
    transform: translateX(0.15rem);
  }

  .cross {
    position: absolute;
    width: 0;
    height: 0;
    pointer-events: none;
  }

  .cross .h,
  .cross .v {
    position: absolute;
    background: var(--role-planned);
    box-shadow: 0 0 4px var(--role-planned);
  }

  .cross .h {
    left: -1.1rem;
    width: 2.2rem;
    top: -0.5px;
    height: 1px;
  }

  .cross .v {
    top: -1.1rem;
    height: 2.2rem;
    left: -0.5px;
    width: 1px;
  }

  .cross::after {
    content: "";
    position: absolute;
    left: -0.45rem;
    top: -0.45rem;
    width: 0.9rem;
    height: 0.9rem;
    border: 1px solid var(--role-planned);
    border-radius: 50%;
  }

  .marker {
    --size: 0.7rem;
    position: absolute;
    width: var(--size);
    height: var(--size);
    min-height: 0;
    margin: calc(var(--size) / -2) 0 0 calc(var(--size) / -2);
    padding: 0;
    border: 1px solid var(--bg);
    background: var(--fg);
    cursor: pointer;
    transition: scale 120ms ease-out;
  }

  .map .marker:hover,
  .map .marker:focus-visible {
    outline: 1px solid var(--fg);
    outline-offset: 2px;
    scale: 1.45;
  }

  .map .marker:active {
    scale: 1.15;
  }

  @media (prefers-reduced-motion: reduce) {
    .marker {
      transition: none;
    }
  }

  .marker.site {
    background: var(--fg);
  }

  .marker.waypoint {
    background: var(--role-operation);
    transform: rotate(45deg);
  }

  .marker.contract {
    background: transparent;
    border: 2px solid var(--role-operation);
    transform: rotate(45deg);
  }

  .marker.flag {
    background: var(--fg);
    clip-path: polygon(0 0, 100% 30%, 15% 60%, 15% 100%, 0 100%);
    border: 0;
  }

  .marker.vessel {
    background: var(--role-selected);
    border-radius: 50%;
  }

  .tip {
    position: absolute;
    z-index: 1;
    display: grid;
    gap: 0.1rem;
    padding: 0.3rem 0.45rem;
    border: 1px solid var(--rule);
    background: color-mix(in srgb, var(--bg) 88%, transparent);
    font-size: 0.65rem;
    letter-spacing: 0.1em;
    white-space: nowrap;
    pointer-events: none;
    transform: translate(0.7rem, -120%);
  }

  .tip.left {
    transform: translate(calc(-100% - 0.7rem), -120%);
  }

  .tip.below {
    transform: translate(0.7rem, 0.7rem);
  }

  .tip.left.below {
    transform: translate(calc(-100% - 0.7rem), 0.7rem);
  }

  .tip span {
    color: var(--dim);
  }

  .legend {
    display: flex;
    flex-wrap: wrap;
    gap: 0.2rem 0.9rem;
    margin: 0;
    padding: 0;
    list-style: none;
    color: var(--dim);
    font-size: 0.62rem;
    letter-spacing: 0.16em;
  }

  .legend li {
    display: flex;
    align-items: center;
    gap: 0.4rem;
  }

  .marker.key {
    position: static;
    --size: 0.55rem;
    margin: 0;
    cursor: default;
  }

  .cursor {
    color: var(--dim);
    font-size: 0.65rem;
    letter-spacing: 0.12em;
    min-width: 10rem;
    text-align: right;
  }
</style>
