# Map layers: comms lines and the surface map

This adds the craft's CommNet links to the 3D map, with a switch to turn them off, and a flat surface map of the centre body that you can zoom and pan, with the landed craft on it and shaded relief from the game's terrain. With SCANsat installed, relief only shows where SCANsat has mapped the altimetry. FLTCOM works the same without SCANsat.

## Set up

1. Quit KSP and CKAN.
2. Build with `tools/build.ps1` and copy `dist/GameData/FLTCOM` over `GameData/FLTCOM`.
3. Start KSP and load a single-player save that has CommNet on (Difficulty settings, "Enable CommNet"). Use a save with at least one relay in Kerbin orbit, a craft at the Mun or Minmus, and a few craft landed on the Mun (a base, a rover, a lander) and on Kerbin.
4. Open the display in the browser.

## Comms lines on the 3D map

1. The header has a new **COMMS** checkbox next to MUTE. It is on by default.
2. With Kerbin as the centre, a thin coloured line goes from each connected craft to the ground station it talks to, or to the relay it goes through. Green is a strong link, yellow middling, red weak.
3. Craft that go through a relay show two lines: craft to relay, relay to ground. Compare with the CommNet overlay in the game's map view: the lines should match the game's green and yellow lines.
4. Zoom out until the Mun spreads away from Kerbin. The lines follow the craft and the Mun.
5. Untick **COMMS**. The lines disappear. Reload the page. The box is still unticked and the lines stay off. Tick it again.
6. Take a craft out of contact (behind the Mun, or with antennas retracted). Its line goes away within a few seconds, and its marker turns red as before.

## Surface map

1. The header has **ORBIT** and **SURFACE** next to the body names. Click **SURFACE**. The 3D map is replaced by a flat map of the centre body.
2. Click **MUN** in the body list. The Mun's map shows each landed craft as a small icon (house for a base, cart for a rover, legs for a lander, diamond for anything else) with its name. Hover an icon to see its name when names would overlap.
3. Compare each icon's place with the craft's position in the game (the dossier shows latitude and longitude). They should match.
4. Zoom with the mouse wheel. The spot under the pointer stays where it is. Drag to pan. On a touch screen, pinch to zoom and drag with one finger. Double-click zooms in. With the map focused, + and - zoom, the arrow keys pan and 0 resets.
5. Click a landed craft. It turns green with a ring, and the dossier shows it. Click **FIND <name>** at the top: the map zooms in on it. Click **RESET**: the whole map again.
6. A small circle marks the ground under each craft in orbit around this body. Clicking it selects that craft.
7. With **COMMS** ticked, dashed lines on the surface map join the craft to the ground stations (Kerbin) or to the orbiters they talk through. Untick **COMMS** and they go away.
8. The bottom line shows the body, the zoom, and the latitude and longitude under the pointer.
9. Click **ORBIT** to go back to the 3D map.

## Relief

The plugin reads the terrain height from the game a little each frame and sends it as shaded relief. Highlands are pale, lowlands dark, slopes facing north-west lit. Below sea level is blue on bodies with air (Kerbin, Eve, Laythe); on airless bodies deep craters stay grey.

1. Open the Mun's surface map. Within a few seconds the flat texture turns into shaded relief, a tile at a time. Big craters should be where they are on the game's own map.
2. While relief loads, fly a craft in the game. Sampling should not cause visible stutter. If it does, note what you were doing.
3. Zoom in on a landed craft. After a second or two the relief sharpens as finer tiles come in. Zoom in further: it sharpens again, down to about one sample per 80 m on the Mun at the finest level.
4. Move the pointer over the map. The bottom line now also shows the height under the pointer, in metres. Compare it with the game's altitude readout when a craft is landed there: they should agree to within a few tens of metres.
5. Try Kerbin (oceans blue, KSC on the coast), Minmus (flats at the bottom) and a body you have never visited. Each should show relief.
6. Switch bodies quickly a few times. The map should keep up, and `fltcom.log` should have no "terrain sampling failed" or "surface request failed" lines.

## With SCANsat

SCANsat is optional. FLTCOM reads it only if it is installed and never needs it.

1. Install SCANsat (CKAN is fine) and start KSP. In `fltcom.log`, near the top, there is one line: `SCANsat found; surface maps show its altimetry coverage`.
2. Use a save where an altimetry scanner (RADAR or SAR) has mapped part of the Mun, and nothing of Minmus.
3. Open the Mun's surface map. The bottom line says `SCANSAT nn% MAPPED`. Compare with SCANsat's own map: the number should be close to SCANsat's altimetry percentage.
4. Relief shows only where SCANsat has mapped. Everywhere else the plain texture shows, darkened. The bands should match SCANsat's altimetry map.
5. Move the pointer over a dark (unmapped) area: no height is shown. Over a mapped area the height is shown.
6. Open Minmus (nothing scanned). The bottom line says `SCANSAT 0% MAPPED` and the map is the plain texture, not darkened and with no relief.
7. Let the scanner run (time warp a while), then look at the Mun's map again. Within about 10 seconds the mapped area grows.

## Without SCANsat, or with a broken SCANsat

1. Remove SCANsat and start KSP. `fltcom.log` has no SCANsat line, the bottom line of the surface map has no SCANSAT entry, and relief shows on every body.
2. If you have an older or newer SCANsat that FLTCOM cannot read, `fltcom.log` has exactly one line saying `SCANsat found, but ...` and `surface maps ignore SCANsat`. The surface map then behaves as without SCANsat: relief everywhere. The game must not throw errors because of FLTCOM (check `KSP.log` for exceptions mentioning FLTCOM).

## CommNet off

1. In the game, go to Settings, Difficulty, and turn off "Enable CommNet". Return to the game.
2. Within a few seconds the **COMMS** checkbox disappears from the header and no lines are drawn.
3. Turn CommNet back on. The checkbox comes back.

## What to send back

- A screenshot of the 3D map with lines, and one of the game's own CommNet map at the same moment.
- A screenshot of the Mun's surface map zoomed in on a landed craft, with relief, and one of the whole Mun.
- Whether you saw stutter while relief was loading.
- With SCANsat: a screenshot of the Mun's surface map next to SCANsat's own altimetry map, and the SCANsat version.
- `GameData/FLTCOM/PluginData/fltcom.log`.
- Anything that looked wrong, for example a line to a station in the wrong place, or a line that stays after the link is gone, or a landed craft in the wrong place on the surface map.
