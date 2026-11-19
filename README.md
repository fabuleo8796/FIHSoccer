# FIH Soccer

A soccer mod for **Flipping is Hard**: a pitch up in the sky, a real ball you hit with Flippy, goals, a scoreboard and a match clock. Play alone, or with everyone in your lobby who has the mod.

## What's in it

- **Modeled in Blender.** A floating island, a striped pitch, glowing boards, goals with real strand nets that ripple when the ball hits them, the ball and the team gems. `blender/model.py` builds everything and exports it into the DLL. To rebuild, run `blender -b --factory-startup --python blender/model.py`.
- **Textures and effects made in Blender.** A mowed grass texture, rock and soil on the island, and LED boards that scroll "FIH SOCCER" and switch to KICKOFF, FIRE SHOT and GOAL! (flashing in the scorer's colour). The ball has an FIH SOCCER print. On top of that: a fire trail, a shockwave ring on hard hits, grass bits and dust when the ball slams down, a ring under Flippy on a double jump, and confetti and fireworks for a goal. `blender/textures.py` makes the textures and `blender/preview.py` renders preview pictures.
- **Real ball physics.** The ball bounces off the boards, posts, crossbar and nets. The harder and faster you flip into it, the harder it flies.
- **Fire shots.** A fast ball catches fire, with a flame trail, sparks and smoke. A really hard hit sets off a fire ring and a "FIRE SHOT!" banner.
- **Double jump.** Press Space again in the air, once per jump. It only works on the pitch.
- **Matches.** Red against blue, with a kickoff countdown, goals, a "GOAL!" banner and the final result. Matches last 3, 5 or 10 minutes, and the ball comes in three sizes (Normal, Big, Mega).
- **Multiplayer.** Everyone in your Steam lobby who has FIH Soccer gets the match. It runs on its own Steam peer-to-peer channel, completely separate from the game's own netcode.
- **Its own menu.** Press **Insert** to start a match, join a team, go back to the pitch, reset the ball, end the match, turn the switches on or off, and see who's playing.

## Install

You need BepInEx 6 (IL2CPP). Copy the `FIHSoccer` folder (`FIHSoccer.dll` and `fihsoccer_glow`) into `BepInEx/plugins/`.

## Settings

These live in `BepInEx/config/com.fabuleo8796.fihsoccer.cfg`:

| Setting | Default | What it does |
|---|---|---|
| Keys / Menu | Insert | Opens and closes the soccer menu |
| Soccer / DoubleJump | true | The double jump on the pitch |
| Soccer / FireEffects | true | Fire on fast balls |
| Soccer / FireSpeed | 16 | The ball speed (m/s) where the fire starts |
| Soccer / KickPower | 1.25 | How hard Flippy hits the ball |

Made by Fabuleo8796.
