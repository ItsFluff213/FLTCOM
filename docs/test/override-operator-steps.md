# OVERRIDE SAFETY: Mun return straight into Kerbin's air

Needs a vessel in a low Mun orbit (about 30 km) with at least 400 m/s left.

1. Select the vessel. In the composer pick TRANSFER, body Kerbin, altitude 30 km. Press BRIEF.
2. Check the briefing. It shows one burn, "leave for Kerbin", and no "capture at Kerbin". The contingencies are red. One reads "direct entry: the pass dips to 30.0 km, into Kerbin's air under 70.0 km; no capture burn". APPROVE is disabled.
3. A dashed amber button "HOLD TO OVERRIDE SAFETY" shows next to the scrub button. Hold it.
4. The briefing comes back. The same reds are now amber and start with "overridden: ". APPROVE is enabled. Hold APPROVE.
5. Let FLTCOM fly the departure burn. Watch the operation.
   - Expect exactly one burn. After it the operation reports "nothing left to burn" and completes.
   - Expect no impact alarm and no Hold for an impact course, even though Kerbin's periapsis is inside the air.
6. In the map view, check the Kerbin periapsis sits near 30 km.
7. Control check: brief the same transfer at 100 km without override. Expect a "capture at Kerbin" burn and no red.

Report: the burn count, any alarm text, and the Kerbin periapsis after the burn.
