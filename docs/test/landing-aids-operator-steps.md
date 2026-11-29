# Landing aids: touchdown marker and flat-spot check

FLTCOM now does two new things on landings:

- A second waypoint shows where the craft will actually touch down. It moves as the landing guidance updates its prediction.
- Before a landing at custom coordinates, FLTCOM checks how steep the ground is. Each lander gets its own limit: half the angle it would tip over at, worked out from where its legs stand and how high its centre of mass sits, and never more than 8°. If the target is steeper than that, the briefing aims at a flat spot nearby instead and says so. You can still insist on the exact spot.
- In the last few hundred metres, the lander reads the ground again. If the spot under it is too steep, it flies to the nearest level ground its fuel reaches and lands there.

The pad and the runway are not checked, because they are flat.

## Set up

1. Quit KSP.
2. Build with `tools/build.ps1` and copy `dist/GameData/FLTCOM` over `GameData/FLTCOM`.
3. Start KSP and load a single-player save that has a lander in a low Mun orbit (10 to 30 km), with enough fuel to land.
4. Fly that lander (it must be the active vessel) and open the FLTCOM display.

## 1. Steep site: the briefing aims at the flat spot

1. Choose LAND. On the surface map, click a crater wall or a hillside. The Mun's crater rims work well.
2. Brief it.
   - The briefing's title line reads `land at` the flat spot's coordinates, not the ones you clicked.
   - The **LANDING SITE** section shows the SLOPE of the spot you clicked in amber, with "OVER x.x°". The x.x is this lander's limit (see step 4).
   - The next row reads **AIMED AT** `FLAT SPOT 500 M NE · 2.1°`.
   - CONTINGENCIES has no slope line, because the plan already avoids the slope.
   - If nothing flat is within 3 km, there is no AIMED AT row. CONTINGENCIES has an amber line ending `nothing flatter than x.x° within 3 km`, and the plan aims at the spot you clicked.
3. Click **LAND ON PICKED SPOT ANYWAY**. A new briefing arrives.
   - The title line shows the coordinates you clicked again.
   - The row reads **FLAT SPOT** instead of AIMED AT.
   - CONTINGENCIES has an amber line like `landing site slopes 9.6° (over 5.0°): the lander may tip or slide; flat ground (2.1°) 500 m NE: use flat spot`. Approval is not blocked: amber only warns.
   - A **USE FLAT SPOT AND BRIEF AGAIN** button takes you back to the briefing from step 2.
4. Check `GameData/FLTCOM/PluginData/fltcom.log`:
   - A line like `stance Mun Lander: 4 feet, centre of mass 1.80 m up, 1.20 m from the edge, tips at 33.7 deg; lands on up to 8.0 deg`. Write down the feet count and the numbers. Fewer than 3 feet means the legs were not read, and the limit falls back to 5.0.
   - A line like `landing site on Mun: slope 9.6 deg, limit 8.0 deg, flat spot 500 m out at 2.1 deg; 1500 terrain samples in 40 ms`. If the briefing felt slow (over half a second), say so.
   - For step 2 only, a line like `landing Mun Lander: target too steep, aiming at the flat spot 500 m NE instead`.
5. Scrub the briefing. The surface map now shows:
   - "SLOPE x.x°" next to TARGET in the header.
   - The slope is amber and a dashed amber ring marks the flat spot.

## 2. Flat site: no warning

1. Choose LAND and click a crater floor or a mare. Brief it.
   - LANDING SITE shows a slope of 6.0° or less and "FLAT", with no flat-spot line.
   - CONTINGENCIES has no slope warning.

## 3. Touchdown marker in flight

1. Approve a custom-site landing on the Mun and let FLTCOM fly it.
   - Once the landing is approved, map view shows two FLTCOM waypoints:
     - **FLTCOM <codename> landing**: the target, with the usual flag icon. The navball points to this one.
     - **FLTCOM <codename> touchdown**: the predicted touchdown, with a pin icon in a different colour.
   - At first the touchdown waypoint sits at or near the target.
2. Watch map view through the deorbit burn and the descent.
   - The touchdown waypoint moves as the prediction changes. It jumps about once a second at most and does not jitter every frame.
   - It ends up close to the target when the guidance is on track.
3. Optional: in map view, click the touchdown waypoint and activate navigation on it.
   - The navball now points to the touchdown.
   - Check that the marker on the navball follows the waypoint as it moves.
   - Switch navigation back to the landing waypoint afterwards.
4. After touchdown, both waypoints disappear within a second or two.
5. Repeat with a landing you scrub or abort mid-descent. Both waypoints disappear.
6. Save and reload during a descent, before touchdown.
   - After the reload there is still exactly one touchdown waypoint, not two.
   - It keeps moving.
7. The FLTCOM display's surface map and marker list must **not** show the touchdown waypoint as a WAYPOINT marker. The target waypoint is listed as before.

## What to send back

1. `fltcom.log`.
2. For each test: pass or fail, plus a screenshot of anything odd.
   - Screenshots of the map view with both waypoints are especially useful, and of the navball if step 3.3 misbehaved.
3. For the steep-site test: the coordinates you clicked and what the briefing said.

## Staging during the landing

1. Land with a stage still attached under the lander, with a little fuel left in it (like a transfer stage).
2. Approve the landing and do not touch staging.
3. Expected: when that stage runs dry, FLTCOM drops it and lights the lander engine within about 2 s. fltcom.log shows `auto-staging <craft> into stage N` during the descent, and the landing carries on.

## Steady steering during the descent

1. Land on the Mun with the same craft that swung before. Watch it from the outside camera.
2. Expected: the nose turns slowly and smoothly, about 4 degrees a second, with no side-to-side swinging. The first turn after the deorbit burn takes a few seconds longer than before.
3. If something knocks it into a spin, the log may show `swinging at ... engine off until it settles`. Expected: the spin dies down within a few seconds, then `settled, steering again`, and the descent goes on.
4. Fail if the log shows `control released: the vessel is spinning`, or if the craft swings back and forth more than once.

## Level ground at touchdown

Use the Mun lander from Set up. Stay on the outside camera for the last 500 m of each landing.

1. Steep target, flat spot aimed at. Brief a hillside as in test 1, keep the AIMED AT briefing, and approve it.
   - fltcom.log shows `descent <craft>: land at ..., lands on up to x.x deg, NNN m/s delta-v` at the start of the descent. The x.x matches the briefing's limit.
   - Near the end, one line like `descent <craft>: landing on the target: slope 2.1° (limit 8.0°), target slope 2.1°; 40 m from the vessel, 0 m from the target, reach 1.2 km; 400 terrain samples; 310 m/s delta-v left`.
   - It lands upright and stays upright.
   - The last line reads like `landed 25 m from the target on ground sloping 2.0 deg, at 1.0 m/s; SAS holds upright`. The "target" here is the flat spot.
2. Steep target, exact spot. Brief the same hillside, click **LAND ON PICKED SPOT ANYWAY**, and approve.
   - The descent line ends `(exact spot)` before `lands on up to`.
   - The touchdown line reads `landing on the target` with the steep target slope. FLTCOM does not divert, because you asked for that spot.
   - The lander may tip. That is expected here. Note whether it did.
3. Steep ground that the briefing did not see. Pick a spot where the briefing says FLAT, but at the edge of a crater rim, so rough ground lies within a few hundred metres. Approve.
   - If the ground under the final descent is steeper than the limit, the touchdown line reads `diverting to level ground: slope 1.5° (limit 8.0°), target slope 9.6°; 300 m from the vessel, 296 m from the target, ...`.
   - The lander climbs or sinks to about 100 m above the ground and flies there at up to 15 m/s, then comes straight down.
   - The last line reads like `landed 296 m from the target, 12 m from the spot it picked on ground sloping 1.2 deg`.
   - If no level ground is in reach, the line starts `nothing level within reach, landing on the least steep ground` instead.
4. No creeping. On any of the landings above, time the last 200 m of height.
   - Expected: well under a minute. Before this change the lander could crawl down the last 190 m at 1 m/s when the ground was lower than the briefing thought.
5. Arriving off target. If a landing comes out of the braking burn a kilometre or more from the target, it should not land where it is.
   - Expected: it flies on at about 100 m up and lands at the target or the flat spot. Before this change it only steered when it was within 2 km, and only slowly.
   - Note how far off it was, from the touchdown line's "from the vessel" distance.

Send back fltcom.log, the `stance` line for each lander you used, and for each test: pass or fail, the touchdown line, the `landed` line, and whether the lander stayed upright.

## High ground on the approach

Use the Mun lander from Set up, with a powerful descent engine (thrust-to-weight on the Mun of 10 or more) if you have one. A low-thrust lander brakes high anyway and tests less. If the lander has a second, weaker engine stage, keep it: test 3 needs it.

1. Target behind a ridge. Pick a level spot just inside a crater rim, on the far side of the crater from where your orbit comes in, so the rim lies across the approach. The rim should stand at least 1 km above the spot. The briefing shows an amber line `high ground on the approach: braking ends at least NNNN m up to clear NNNN m ground N.N km before the target, at lat lon (NNN terrain samples)`. The ground height should match the rim in the map view. Approve.
   - In fltcom.log, a line like `descent <craft>: braking ends at least 2891 m up to clear 2691 m ground 5.0 km before the target, at 5.34 N 40.72 E (...); 48.5 km from the target, 8100 m up` appears when braking starts, and again whenever the high ground ahead changes by 100 m or more.
   - Once the rim is behind, `descent <craft>: no high ground left between the vessel and the target`.
   - On the outside camera the lander passes over the rim with clear height, and only then drops toward the target.
   - It lands on the target, not on the rim.
2. Fast and low. On the same approach, or one where the craft comes in low over rising ground, watch for `descent <craft>: too fast and low for the ground ahead, full-thrust stop at NNN m up, NNN m/s across, ...` followed by `stop done, braking again`. During the stop, the lander burns at full thrust and holds or gains height. It never sinks toward the ground ahead. If neither line appears, the plan had enough room. Note that, it is not a fail.
   - `Brake -> Final` only appears below 30 m/s across. Note the "m/s across" figure on that line.
3. Weaker stage mid-brake. Repeat test 1 with a lander that stages to a weaker engine while braking.
   - After staging, the braking continues and the lander still clears the rim. Watch the `braking ends at least` line, which is re-read after the stage change.
   - It may hold its height and fly on toward the target rather than descend. Touchdown should be under 3 m/s.
4. Stance. When the legs go down during the descent, a second `stance <craft>: N feet, centre of mass X.XX m up, ...` line appears. X.XX should be positive, about the height of the craft's centre above its feet. Before the legs go down, the line reads `legs folded, ... until they are down`.

Send back fltcom.log and the descent CSV from `GameData/FLTCOM/PluginData/descents/`. The CSV has two new columns, `floor_m` and `stopping`. For each test, send pass or fail and these lines: `high ground on the approach` from the briefing, every `braking ends at least` and `no high ground left` line, every `full-thrust stop` and `stop done` line, `Brake -> Final`, the touchdown line, `landed`, and both `stance` lines.

## Braking planned on the stages

The braking now plans its stop on the stages the lander will fire in turn, each with the engines that will actually push (thrust limiters applied, shut-down engines left out) and the fuel each can draw, instead of assuming the engine burning now keeps going. Use the 18:47 lander (a 215 kN descent stage with about 0.84 t of fuel, then the 60 kN stage) unless a step says otherwise.

1. Direct landing, the 18:47 flight again. From Kerbin orbit, brief a direct landing on the Mun at 10.92 S 52.24 W. The briefing approves.
   - While still in Kerbin orbit, fltcom.log has `landing <craft>: drag area ...; frame longitude X vs game Y over Mun`. X and Y should agree to within 0.01. Before this change, Y was the longitude over Kerbin and the two were far apart.
   - When the descent begins: `descent <craft>: brake plans on stages 3→2 (at the start): stage 3 215 kN, fuel 0.84 t, burns NN s, NNN m/s; stage 2 60 kN, fuel 2.00 t, burns NNN s, NNNN m/s; stop from NNN m/s takes NNNNN m and NNN s`. The stage numbers, kN and tonnes should match the staging list and the fuel gauges.
   - At `Coast -> Brake`, the same line again with `(braking starts)`.
   - When stage 3 runs dry, the lander stages and the line appears again with `(staged to 2)`, listing only stage 2.
   - Touchdown under 3 m/s. Before this change the 60 kN stage took over 5.9 km up at 422 m/s down and could not stop.
2. Short stage from orbit, the 16:00 flight again. Drain the 215 kN stage to about 0.24 t (about 110 m/s), from a 20 km Mun orbit, and land at 5.4 N 42.17 E behind the high ground. Approve.
   - The `brake plans` line shows stage 3 with about 0.24 t and a few seconds of burn.
   - It brakes earlier and higher than before: the `Coast -> Brake` line comes at a greater height than in the 16:00 log.
   - It stages mid-brake, clears the high ground, and touches down under 3 m/s.
3. Thrust limiter. Before briefing, set the descent engine's thrust limiter to 50 %. Brief a landing from orbit.
   - The `brake plans` line at the start shows half the engine's thrust, for example `stage 3 108 kN` instead of 215, and a burn twice as long.
   - The landing touches down under 3 m/s.
   - Set the limiter back to 100 % afterwards.
4. Engine shut down. On a stage with two engines, shut one down from its right-click menu before the descent begins.
   - The `brake plans` line shows only the running engine's thrust for that stage.
5. A lander that cannot stop. Put a small engine (the Ant, or any engine with its thrust limiter turned down until the lander's thrust-to-weight on the Mun is under 1) on the last descent stage, with plenty of fuel. Brief a landing.
   - The briefing refuses with a red line: `abort: the stages cannot stop the descent, braking on stages ...: stage N N kN, fuel N.NN t, ...; cannot stop from NNN m/s: full thrust takes off only NNN m/s against gravity before the last stage runs dry; more thrust or more fuel in the descent stages lands it`.
   - For a direct landing, the same reason is the refusal text.
   - If the small engine is the lander's only engine, the refusal is earlier and shorter: `thrust-to-weight N.NN on Mun is too low to brake for touchdown`. That number is the best any stage reaches, at the mass it lights at.
   - If the stop can just be made but the small engine is still burning at touchdown, the refusal reads `thrust-to-weight N.NN on Mun at touchdown, on stage N, is too low to land under control`. Under 1.10 at the mass that stage lights at is refused.
   - Raise the limiter until the briefing approves. If you then see an amber `the predicted descent meets the ground at NN m/s ...` line, the briefing's simple prediction is worried but the stages can stop. Fly it and report the touchdown speed.
6. A weak engine that lights first (optional). If you have a lander whose first descent stage has a weak engine and plenty of fuel (thrust-to-weight on the Mun under 1 at full mass) and a stronger engine on the stage after it, brief a landing.
   - Before this change the briefing refused it as too weak to brake. Now it approves, and the `brake plans` lines name both stages. Fly it: the weak stage burns first, the strong one lands.

If the descent's guidance ever throws, fltcom.log shows `GUIDANCE ERROR, holding the last throttle and direction for up to 2.00 s: ...`. Then either `guidance recovered after N failed ticks` follows, or, after 2 s, `GUIDANCE ERROR for 2.00 s (N ticks): throttle cut, control handed back`. You do not need to cause this; send it back if you see it.

Send back fltcom.log and the descent CSVs. For each test, send pass or fail and these lines: every `brake plans on stages` line, `frame longitude` (test 1), `Coast -> Brake`, the touchdown line, `landed`, and any red or amber briefing line.
