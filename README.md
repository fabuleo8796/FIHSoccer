# FIH Soccer

A soccer mod for **Flipping is Hard**: a pitch up in the sky, a real ball you hit with Flippy, goals, a scoreboard and a match clock. Play alone, or with everyone in your lobby who has the mod.

## What's in it

- **A new home screen.** The game's main menu becomes the FIH Soccer title screen. A live 3D pitch floats in its own sky with clouds, and the team gems play a demo match behind the menu, with goals, fire shots and LED boards. On top sit a 3D title rendered in Blender, PLAY, JOIN A LOBBY, CUSTOMIZE, SETTINGS and SOCCER SETTINGS, a LIVE demo score, and a player card with your goals, matches, fire shots and wins. These buttons press the game's own buttons, so saves, lobbies and settings work as usual. PLAY (solo) uses a soccer save of its own. The first time, it makes one in an empty slot and finds it again by its world ID, so your runs are never touched. Behind a loading screen of the live pitch it opens that save, skips the new-world intro, and starts a match on clear ground beside the map. PLAY WITH FRIENDS uses the multiplayer save, which hosts a lobby. CLASSIC MENU (or the Home switch in the config) brings back the normal menu for speedruns. The mockups are in `design/home.html`.
- **Modeled in Blender.** A floating island, a striped pitch, glowing boards, goals with real strand nets that ripple when the ball hits them, the ball and the team gems. `blender/model.py` builds everything and exports it into the DLL. To rebuild, run `blender -b --factory-startup --python blender/model.py`.
- **Textures and effects made in Blender.** A mowed grass texture, rock and soil on the island, and LED boards that scroll "FIH SOCCER" and switch to KICKOFF, FIRE SHOT and GOAL! (flashing in the scorer's colour). The ball has an FIH SOCCER print. On top of that: a fire trail, a shockwave ring on hard hits, grass bits and dust when the ball slams down, a ring under Flippy on a double jump, and confetti and fireworks for a goal. `blender/textures.py` makes the textures and `blender/preview.py` renders preview pictures.
- **A whole stadium, modeled in Blender.** Two tiers of real concrete steps all round the pitch, an LED ribbon on the concourse, a white facade with red and blue ribs, a roof ring on columns with a light strip and trusses, four floodlight towers, two LED screens behind the goals, the players' tunnel, dugouts, corner flags, and a big floating rock under it all. `blender/stadium.py` builds it.
- **A crowd of about 5,000 fans.** The fans are little phones with faces on their screens, red on the red half and blue on the blue half, sitting on stadium chairs. They jump with their arms up when their team scores, get up with an "ooh" on fire shots, clap through the kickoff countdown, and do a Mexican wave now and then. You hear their murmur, their oohs and their roar.
- **Real ball physics.** The ball bounces off the boards, posts, crossbar and nets. The harder and faster you flip into it, the harder it flies. The ball is solid for your Flippy: you can stand on it or pin it against a board, and it never gets pushed through the grass or a board. If it ever ends up somewhere it can't be, it comes back in at the same spot instead of the middle.
- **Fire shots.** A fast ball catches fire, with a flame trail, sparks and smoke. A really hard hit is a fire shot: it flies harder and drops slower, so it carries further, wrapped in a flame shell modeled in Blender, with a fire ring, a "FIRE SHOT!" banner and the crowd's "ooh".
- **Double jump.** Press Space again in the air, once per jump. It works like a second normal jump, as strong as your own jumps, and goes the way Flippy points: straight up when he's upright, more forward when he leans. It only works on the pitch.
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
| Soccer / FirePower | 1.3 | How much harder a fire shot flies than a normal hit |
| Soccer / DoubleJumpPower | 1 | The double jump's strength, compared with your normal jump |
| Soccer / Stadium | true | The stadium and the crowd round the pitch |
| Soccer / CrowdSounds | true | The crowd's murmur, oohs and roar |
| Home / SoccerHomeScreen | true | The FIH Soccer home screen (off: the classic menu) |
| Home / StartMatchWhenPlaying | true | After PLAY, start a match as soon as you're in the world |
| Home / QuickPlay | true | PLAY goes straight to the pitch (off: the game's save list) |
| Soccer / SoundVolume | 0.8 | Volume of the soccer sounds |
| Debug / Commands | false | For testing only: test commands from a file |

Made by Fabuleo8796.
