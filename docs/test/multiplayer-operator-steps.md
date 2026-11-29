# Testing FLTCOM on a Luna Multiplayer server

FLTCOM no longer switches itself off when Luna Multiplayer is installed. While you are connected to a server it runs in server mode:

- It flies only the ship you are flying.
- It asks before it switches to another ship. In single-player it switches by itself.
- It does not burn ships in the background, so group operations (constellations) are refused on a server, and a group operation that was already running holds.
- It does nothing while you spectate another player's ship.
- It refuses to plan for a ship another player is flying.
- Warps were already asked before. They still are. If the server does not allow warping, the burn just comes in real time.

When you are not connected (single-player, even with Luna Multiplayer installed) nothing changes.

## Set up

1. Quit KSP.
2. Build with `tools/build.ps1` and copy `dist/GameData/FLTCOM` over `GameData/FLTCOM`. Keep your other mods.
3. Start KSP.

## Single-player with Luna Multiplayer installed

1. Load a single-player save. The FLTCOM toolbar button should open the display, not say "LINK DENIED".
2. Plan and fly a circularize burn. FLTCOM should switch ships by itself as before.

## On the server

1. Connect to the server. When you are in the game, a message at the top of the screen should say "FLTCOM server mode".
2. Launch a rocket with the FLTCOM launch autopilot. It should fly the whole ascent as usual.
3. Plan a burn for a ship you are not flying. When it is due, FLTCOM should ask "switch to vessel … on a server FLTCOM switches ships only when you say so". Say yes. It should switch and fly the burn.
4. Try to plan an operation for a group. It should be refused with "on a server FLTCOM flies only the ship you fly".
5. If another player is online: switch to a ship they are flying (you spectate it). FLTCOM should do nothing. Try to plan a burn for it. It should say "… is flown by <name> on the server".
6. Disconnect. The message should say "FLTCOM single-player mode".

## What to send back

1. `GameData/FLTCOM/PluginData/fltcom.log`. Copy it before you restart KSP, because it is cleared on each start. Look for the lines `Luna Multiplayer found`, `FLTCOM server mode` and `mods:`.
2. For each step, whether it did what the step says. If not, say what happened instead.
3. If `Luna Multiplayer found` ends with "could not read …", send that line. It means this version of Luna Multiplayer is different from the one FLTCOM was built against.
