# Day and night on the surface maps

FLTCOM now shows where it is night on a body:

- On both surface maps (SURFACE mode and the landing-site map in LAND), the night side is darker, a thin line runs along the terminator, and a small crescent moon sits inside the night.
- Hovering a map adds DAY or NIGHT to the coordinates at the bottom.
- A landing briefing's LANDING SITE section has a TOUCHDOWN row: DAY or NIGHT at the moment of touchdown, and how long until the sun sets or rises there.

The display works this out from the orbits it already gets; nothing new comes from the game. It treats the ground as a smooth ball and the sun as a point, so near the terminator, hills, crater walls and the sun's width can make the game look a few minutes off.

## Set up

1. Quit KSP.
2. Build with `tools/build.ps1` and copy `dist/GameData/FLTCOM` over `GameData/FLTCOM`.
3. Start KSP and load a single-player save with a craft in Mun orbit that can land.
4. Open the FLTCOM display.

## 1. The lit side matches the game

1. In KSP, open the map view and focus the Mun. Note which side of the Mun is lit, and a crater or the craft's position near the edge between light and dark.
2. In FLTCOM, choose SURFACE and MUN.
   - The darker half of the map is the side that is dark in KSP.
   - The terminator line passes close to the edge you noted.
   - The moon icon sits in the middle of the darker half and is never on top of a craft, flag or site marker.
3. Hover a spot just inside the darker half: the readout ends in `· NIGHT`. Just outside it: `· DAY`.
4. Do the same on Kerbin: KSC at night in the game should be inside the darker half.

## 2. The night moves west

1. Warp at 100x for a minute or two of game time while watching the SURFACE map of the Mun.
   - The dark half and the moon icon slide west (to the left), and wrap around at the map's edge.
   - The map keeps redrawing; it does not freeze or flicker.

## 3. Touchdown in the dark or in daylight

1. Choose LAND for the craft in Mun orbit. The landing-site map shows the same darker half, line and moon, with the target crosshair and markers still visible on top.
2. Click a spot well inside the light half and brief it.
   - LANDING SITE shows `TOUCHDOWN DAY · SUNSET ... LATER`.
3. Scrub, click a spot well inside the dark half and brief again.
   - LANDING SITE shows `TOUCHDOWN NIGHT · SUNRISE ... LATER`.
4. Approve the night landing and fly it out.
   - The craft should touch down in the dark, and the sun should come up about the time the briefing said (Mun days are long, so a check by warping is enough).
5. If a landing right next to the terminator comes out the other way, note how far from the line it was. Near the line the smooth-ball shortcut can be a few minutes off.

## Report back

- Did the darker half match the dark side in KSP on the Mun and on Kerbin?
- Did it move west during warp?
- Did TOUCHDOWN say DAY or NIGHT correctly, and was the sunrise or sunset time about right?
