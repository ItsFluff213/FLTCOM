# Surface analyser operator steps

What changed: before a landing, FLTCOM reads the ground round the target and checks how steep it is. Ground steeper than the lander can stand on is ruled out. That limit is half the angle the lander tips over at, from its legs and centre of mass, at most 8°, and 5° when its stance cannot be read. Of the level ground that is left, the nearest spot wins, but more room counts: each metre of level ground round a spot counts as 2 m nearer, up to 150 m of room. So a roomy flat area up to 300 m farther away beats a cramped one. The briefing has a LANDING SITE section that says where the plan lands, why, and what the rule is. The surface map rings the picked spot. A button lets you land on the exact spot instead.

In flight, the braking stays 200 m over the highest ground between the vessel and the target. If ground ahead comes up before the vessel could stop, the braking turns into a full-thrust stop. When the final descent begins, it picks again among the level ground within reach. The descent readout shows HIGH GROUND, TERRAIN and SPOT lines.

This is the fallback build on top of release 5a57647. Ascent, circularization and the burn executor are the same as in that release.

Saves used: `fltcom-land-mun` (FLT Lander M, the stock Two-Stage Lander, in a 20 km Mun orbit). The play-test script installs it. There is nothing to build.

## Set up
1. Close KSP. In PowerShell, in the FLTCOM folder, run `tools/play-test.ps1` and wait until it says it is ready.
2. Start `KSP_x64.exe` directly, not through Steam. Click Resume Game.
3. Open the address the script printed (default http://127.0.0.1:47800/) in a browser.
4. When you are done with every test, quit KSP and run `tools/play-test.ps1 -Off`.

## Test 1: a level target is kept
1. Load `fltcom-land-mun`. Select FLT Lander M. Compose LAND, pick a spot on a wide crater floor on the surface map (the dark flat patches), then click BRIEF.
   Pass: the LANDING SITE section shows the target with a slope under the limit, for example `1.2° OF 5.0° · 150+ m LEVEL ROUND · 0.85 km²`. The reason line starts `target is level`. There is no amber `landing moved` line. The PICK RULE line reads `ground steeper than 5.0° is out; of the rest the nearest wins, ...`.
   If the reason reads `target is level ...; aiming at level ground ... m ...; the target has only ... m of room` and the map rings a spot nearby, the target was level but cramped and the plan moved to roomier ground. That is a pass too; note the numbers.

## Test 2: a steep target moves to level ground
1. Compose LAND again, this time on a crater wall or a hillside, then BRIEF.
   Pass: the target line is amber and reads like `14.8° · OVER THE 5.0° THIS LANDER STANDS ON`. The reason reads `target slopes ...; aiming at level ground ... m <direction> (...)`. The contingencies show an amber `landing moved: ...` line. The surface map header says LANDING ON with new coordinates, and a solid ring marks the picked spot.
2. Click LAND ON THE EXACT SPOT INSTEAD.
   Pass: the briefing comes back for the same target. The ring on the map turns dashed. The reason now reads `...; better level ground ...; landing on the exact spot as asked`, and the amber line reads `landing site slopes ... the lander may tip or slide; level ground ... use flat spot`. The button now reads USE THE PICKED SPOT.
3. Click USE THE PICKED SPOT, then APPROVE and let FLTCOM fly the landing.
   Pass: the vessel lands at or near the ringed spot and stays upright. During the final descent the readout's SPOT line names the touchdown, for example `TARGET · 1.4° · 0 m FROM TARGET` or `LEVEL GROUND · 2.1° · 180 m FROM TARGET`. The final slope of the landed vessel is a few degrees at most.

## Test 3: high ground on the way in
1. Press F9 to reload, or load `fltcom-land-mun` again. Pick a level target just behind a high crater rim, as seen from the direction the lander orbits in (the rim between the lander and the target). BRIEF and APPROVE.
   Pass: during the braking the readout shows HIGH GROUND with an altitude above the rim. The vessel stays well over the rim and does not touch it.
2. If the braking would reach the rim too fast, the TERRAIN line reads `GROUND AHEAD · FULL STOP` in amber, and the engines go to full thrust.
   Pass: the vessel stops or climbs before the rim, then continues down. It does not hit the ground before the target area.

## Test 4: nothing level nearby
1. Compose LAND on a steep mountain side with no flat ground within about 3 km (for example high on a mountain range), then BRIEF.
   Pass: the reason reads `target slopes ...; nothing level within 3 km`, the amber line says `nothing flatter than ... within 3 km`, and there is no ring on the map. The briefing can still be approved.
2. You do not need to fly this one. If you do, the SPOT line should read `LEAST STEEP · ...` in amber.

## What to report
For each test: pass or fail, the LANDING SITE lines, and for flown landings the final slope and whether the lander stayed upright. Note any landing that ended more than 300 m from the ringed spot.
