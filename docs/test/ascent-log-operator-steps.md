# Recording launches to find out why light rockets flip

FLTCOM now writes a log of every autopilot ascent. It changes nothing about how the rocket flies. The goal is to collect many launches, including ones that flip, so we can see what the autopilot did and what the air did.

## Set up

1. Quit KSP and CKAN.
2. Build with `tools/build.ps1` and copy `dist/GameData/FLTCOM` over `GameData/FLTCOM`. Do not use `tools/play-test.ps1`: it parks every other mod, and these tests should run with your usual mods and other people's rockets.
3. Start KSP and load a single-player save. Do not connect to a multiplayer server, so server time corrections cannot change the result.

## Launch several rockets

1. Launch a heavy rocket that flies fine (Kerbal X works) with the FLTCOM launch autopilot. Let it run until the ascent is done.
2. Launch an ultra-light rocket that flips. Let it fly until it flips or reaches space. If you can, do not take over the controls, so the log shows what the autopilot did.
3. Launch as many other designs as you like, including rockets other people built. A light one, a heavy one, a tall one, a stubby one. More variety is better.

## Where the files are

- Each ascent writes one CSV file in `GameData/FLTCOM/PluginData/ascents/`. The name is the launch time and the vessel name, for example `20261124-153012-Kerbal X.csv`.
- The first lines start with `#` and give the vessel name, part count, launch mass, launch TWR and the planet.
- When an ascent ends or is stopped, one summary line is added to `GameData/FLTCOM/PluginData/fltcom.log`. It starts with `ascent log`, names the CSV and says max q, max angle of attack, and when the rocket first went unstable (or "stayed stable").
- `fltcom.log` is cleared each time KSP starts, so copy it before you restart the game.
- The first line after startup in `fltcom.log` starts with `mods:`. It lists the loaded mod assemblies. Keep it, we need it for the Luna Multiplayer check.

## What to send back

1. The whole `ascents` folder.
2. `fltcom.log`.
3. A line for each rocket saying which one flipped and which flew fine, and roughly where in the flight it flipped.

If a CSV is missing, the summary line says `csv not written`. Send `fltcom.log` anyway.
