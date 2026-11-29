# Direct landing: from Kerbin orbit straight down on the Mun or Minmus

FLTCOM can now land on another body without parking in orbit around it first. One operation flies three burns:

1. The transfer burn out of Kerbin orbit.
2. A small **landing aim** about halfway there. It bends the pass so it meets the ground over the target.
3. The **descent**, from the moment the vessel enters the moon's sphere of influence. The landing guidance trims the path, coasts (with time warp), brakes and touches down, as it does for a landing from orbit.

Bodies with air are refused. Coming straight in, the vessel would hit the air faster than escape speed, and FLTCOM does not model entry heating.

## Set up

1. Quit KSP.
2. Build with `tools/build.ps1` and copy `dist/GameData/FLTCOM` over `GameData/FLTCOM`.
3. Load a save with a lander in a low circular Kerbin orbit (about 80 km), near-equatorial, with about 2400 m/s for the Mun or 1900 m/s for Minmus. Thrust-to-weight on the Mun must be at least 1.1.
4. Fly that lander and open the FLTCOM display.

## 1. Brief it

1. Choose LAND. A new **LAND ON** selector shows `THE BODY ORBITED` and every other body, written as `MUN, STRAIGHT FROM THIS ORBIT`. Pick MUN.
   - The surface map switches to the Mun.
   - LAND AT offers only CUSTOM LAT/LON, because the pad and the runway are on Kerbin.
2. Click a spot near the Mun's equator on the side that faces the way you come in. Brief it.
   - The title line reads `land at 3.00 N 60.00 E on Mun, straight from orbit around another body`.
   - BURN TIMELINE shows the transfer burn, `landing aim` (a few to about 70 m/s), and `descent`.
   - A new **DIRECT LANDING** section shows ARRIVES AT (speed at the target's height before braking, about 870 m/s on the Mun in testing, less on Minmus), DIRECT (the whole operation), ORBIT FIRST (a transfer into low orbit, a deorbit and the same descent), and which one saves how much. On the Mun the two came out within a few m/s in testing.
   - If capturing first is cheaper, CONTINGENCIES has an amber line `capturing into low orbit first and landing from there costs N m/s, M less than landing directly`.
3. Refusals to check, each a red line and no approval:
   - A spot on the far side of the Mun from where the pass comes in: `the target is round the far side of Mun from this approach: ...; pick a site nearer or land from orbit`.
   - LAND ON DUNA or EVE from a Kerbin orbit: `Duna has an atmosphere: a direct landing would hit it at over N m/s and FLTCOM does not model entry heating; transfer into orbit first, then land`. (From Kerbin orbit a planet transfer can also be refused earlier for another reason. Either is fine, as long as nothing is approved.)
4. Write down the four DIRECT LANDING numbers and the three burns' delta-v.

## 2. Fly it

1. Approve. Let it warp to the transfer burn and fly it. Don't touch the controls.
2. After the transfer burn the operation re-plans from the path actually flown. The operation's note reads `...; landing aim of N m/s re-planned from the path flown`. If the error is large, the operation holds with `a course correction of N m/s needs a new briefing` instead. Note which one happened.
3. The landing aim flies about halfway, then the vessel coasts. The descent does not start until the vessel is inside the Mun's sphere of influence, even if its planned start time has passed.
4. Inside the sphere the landing guidance takes over. It makes small corrections, then warps through the coast and stops warp before braking.
5. It brakes and lands. Note whether it stays upright.

## 3. What to send back

From `GameData/FLTCOM/PluginData/fltcom.log`, for each landing:

- The descent's first line: `descent <vessel>: land at ... lands on up to ...`.
- The warp lines:
  - `descent <vessel>: warp on to UT X, L s before braking at UT B`
  - `descent <vessel>: warp off at UT Y (asked for UT X), <phase> ...`

  Check that Y is within a few seconds of X and that the braking line comes after it.
- Every phase line: `descent <vessel>: Correct -> Coast at ...`, `Coast -> Brake ...`, `Brake -> Final ...`.
- The touchdown line and the `landed N m from the target` line.
- Any `ALARM` line.

Also send:

- The DIRECT LANDING numbers from the briefing.
- The operation's notes after each burn.
- The touchdown speed if you saw it.
- Pass or fail for each body: within 500 m of the target at under 3 m/s.
