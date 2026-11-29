# Launch to orbit under Luna Multiplayer time sync

The moon goon stopped short of orbit on a Luna Multiplayer server (Pe 58.7 km and 62 km instead of 75 km). The server's time sync jumps the game clock about 3 to 4 s forward every 10 s while the ship barely moves. The finishing burn followed the stock maneuver node, and the node aims at a fixed time. Each jump left the burn further behind that time, so it ended on a tilted orbit.

What changed:

- The finishing burn of a launch now steers to the planned orbit from where the ship is right now. It ignores the clock and stops when the orbit matches the plan.
- If the finishing burn still leaves the path dipping into the air, FLTCOM now flies the small trim burn at apoapsis first. It only raises the impact alarm when that trim cannot save the orbit.
- FLTCOM now finds Luna Multiplayer again. KSP lists it as `LMP`, not `LmpClient`, so the server rules (only fly the ship you fly, wait while spectating) were switched off.

Other burns (transfers, plane changes, landings) still fly their maneuver node as before.

## Set up

1. Quit KSP.
2. Build with `tools/build.ps1` and copy `dist/GameData/FLTCOM` over `GameData/FLTCOM`.
3. Start KSP.

## Test 1: on the Luna Multiplayer server

1. Connect to the server you used for the failed flights.
2. Look in `GameData/FLTCOM/PluginData/fltcom.log`. There must be a line `Luna Multiplayer found`. If it says `could not read ...`, send that line.
3. Put the moon goon on the pad and brief a launch to 75 km with FLTCOM. Approve it.
4. Watch the finishing burn near apoapsis:
   - The ship turns by itself and holds its attitude. SAS shows Stability Assist, not Maneuver. This is expected.
   - The stock maneuver node stays on the map, but its blue marker may drift and still show some m/s at the end. Ignore it. FLTCOM no longer flies by it.
5. When the burn ends, the orbit in the map should be about Pe 70 to 75 km and Ap 75 to 80 km. No ALARM should appear.

## Test 2: single player

1. Load a single-player save.
2. Launch the moon goon and a Kerbal X to 75 km with FLTCOM.
3. Both should end at about Pe 70 to 75 km with no alarm. `fltcom.log` must not have a `Luna Multiplayer found` line here.

## Log lines to check in fltcom.log

- `burn <codename> #1: burn complete, ... m/s left; e=... pe=... ap=...`: `pe` should be above 70000. The m/s left should be under 1.
- If the burn falls short, you may see `trim burn of X m/s added before the path drops under 70 km`. Then a second short burn flies at apoapsis and ends with a second `burn complete` line. That is the new rescue path. Tell us if you see it.
- `ALARM` after the finishing burn should only appear together with `a trim of X m/s would need a new briefing or lights too late`. Send the whole line if it does.

## What to send back

1. `fltcom.log`.
2. The `ascents` folder from `GameData/FLTCOM/PluginData/`.
3. For each flight: server or single player, the final Pe and Ap, and whether an alarm or a trim burn appeared.
