# FIH Soccer

A soccer mod for **Flipping is Hard**: a pitch up in the sky, a real ball you hit with Flippy, goals, a scoreboard and a match clock. Play alone, or with everyone in your lobby who has the mod.

## What's in it

- **A new home screen.** The game's main menu becomes the FIH Soccer title screen. A live 3D pitch floats in its own sky with clouds, and the team gems play a demo match behind the menu, with goals, fire shots and LED boards. On top sit a 3D title rendered in Blender, PLAY, HOST A MATCH, JOIN FRIENDS, TRAINING, CUSTOMIZE, SETTINGS and SOCCER SETTINGS, a LIVE demo score, and a player card with your goals, matches, fire shots and wins. These buttons press the game's own buttons, so saves, lobbies and settings work as usual. PLAY (solo) uses a soccer save of its own. The first time, it makes one in an empty slot and finds it again by its world ID, so your runs are never touched. Behind a loading screen of the live pitch it opens that save, skips the new-world intro, and starts a match on clear ground beside the map. HOST A MATCH uses the multiplayer save, which hosts a lobby your friends can join. CLASSIC MENU (or the Home switch in the config) brings back the normal menu for speedruns. The mockups are in `design/home.html`.
- **Modeled in Blender.** A floating island, a striped pitch, glowing boards, goals with real strand nets that ripple when the ball hits them, the ball and the team gems. `blender/model.py` builds everything and exports it into the DLL. To rebuild, run `blender -b --factory-startup --python blender/model.py`.
- **Textures and effects made in Blender.** A mowed grass texture, rock and soil on the island, and LED boards that scroll "FIH SOCCER" and switch to KICKOFF, FIRE SHOT and GOAL! (flashing in the scorer's colour). The ball has an FIH SOCCER print. On top of that: a fire trail, a shockwave ring on hard hits, grass bits and dust when the ball slams down, a ring under Flippy on a double jump, and confetti and fireworks for a goal. `blender/textures.py` makes the textures and `blender/preview.py` renders preview pictures.
- **A whole stadium, modeled in Blender.** Two tiers of real concrete steps all round the pitch, an LED ribbon on the concourse, a white facade with red and blue ribs, a roof ring on columns with a light strip and trusses, four floodlight towers, two LED screens behind the goals, the players' tunnel, dugouts, corner flags, and a big floating rock under it all. `blender/stadium.py` builds it.
- **A crowd of about 6,000 fans.** The fans are little phones with faces on their screens, red on the red half and blue on the blue half, sitting on stadium chairs, in 144 groups that each move on their own. They murmur and sway, little pockets get hyped and wave, they get up when an attack nears a goal, jump and wave when their team scores (the other half sits down), go "ooh" on special shots, clap through the kickoff, do Mexican waves, and the winners celebrate at full time. You hear their murmur, their oohs and their roar.
- **CPU players.** Bots fill each team up to 1v1, 2v2 or 3v3 round whoever plays, in four levels: Easy, Normal, Hard and Pro. They look like the crowd's phones at Flippy's size, with a gem over their heads. They chase the ball, line up behind it, shoot, dribble, go up for headers, clear it from their own end, and one keeps goal when a team has two or more (with dives). In multiplayer the host's game runs them and everyone sees the same bots.
- **CPU players look like Muddy.** They wear the game's own Muddy (its cover, the default face, its flower hat and outlines), borrowed from the game's loaded skins while it runs. Nothing from the game is copied into the mod. Set `[Bots] Look = Phone` for the crowd's phones instead.
- **Graphics settings (only your game).** **Cloth nets** make the goal nets real cloth that bulges and swings when the ball hits. **Ultra realistic** adds shiny materials and a reflection probe (the ball, the frames, paint, steel and glass reflect the stadium), bumpy grass, rock and soil, bloom, richer colour, glowing floodlights and crowd shadows, at the pitch and on the soccer home screen. Both are in the soccer menu and in SOCCER SETTINGS.
- **Training.** The basics, one drill after another: a goal, the double jump, a blue shot, a fire shot, a purple shot, a flip reset, and a fire goal. A card under the scoreboard says what to do, and the drill moves on once you've done it. Backspace starts a drill again, and the soccer menu skips a drill or leaves. Start it from TRAINING on the home screen or from the soccer menu.
- **Real ball physics.** The ball bounces off the boards, posts, crossbar and nets. The harder and faster you flip into it, the harder it flies. The ball is solid for your Flippy: you can stand on it or pin it against a board, and it never gets pushed through the grass or a board. If it ever ends up somewhere it can't be, it comes back in at the same spot instead of the middle.
- **Special shots.** A strong hit is a **blue shot** (blue flames). A harder one is a **fire shot**: it flies harder and drops slower, so it carries further. A fire-shot hit while you're in the air is a **purple shot**, which is super fast. Each one is wrapped in a flame shell modeled in Blender, in its own colours, and the crowd goes "ooh".
- **Flip resets**, as in Rocket League. In the air, land on the ball with Flippy's underside and your double jump comes back, with a chime.
- **Double jump.** Press Space again in the air, once per jump. It's a strong fresh jump (at least 9.5 m/s up) that keeps all your speed, and goes the way Flippy points: straight up when he's upright, more forward when he leans. It only works on the pitch.
- **Matches.** Red against blue, with a kickoff countdown, goals, a "GOAL!" banner and the final result. Matches last 3, 5 or 10 minutes, and the ball comes in three sizes (Normal, Big, Mega).
- **Multiplayer.** Everyone in your Steam lobby who has FIH Soccer gets the match. It runs on its own Steam peer-to-peer channel, completely separate from the game's own netcode.
- **Host and join friends.** HOST A MATCH puts you straight on the stadium, in a warm-up lobby: the ball is free, there's no clock and no CPUs, and goals don't count. The soccer menu is your lobby screen. It lists your friends who are online with an INVITE button each (a real Steam invite that pops up for them, no Steam overlay needed), plus Steam's own invite window, and shows everyone in the lobby with a mark for who has FIH Soccer. Nothing starts until you press START MATCH. JOIN FRIENDS on the home screen lists your Steam friends who are playing with FIH Soccer: who is hosting, how many players are in, and a JOIN button. Friends who join (or accept your invite) land on the pitch with you and warm up, and your START puts everyone on their side for the kickoff. At full time everyone stays at the stadium: the host can press REMATCH, and LOBBY (or 15 seconds later) takes everyone back to the warm-up lobby. The soccer menu also has the way back to the normal world. (The mod marks itself in Steam's rich presence and lobby data, so friends with the mod can find each other.)
- **Its own menu.** Press **X** to start a match, join a team, go back to the pitch, reset the ball, end the match, turn the switches on or off, and see who's playing.

## Install

You need BepInEx 6 (IL2CPP). Copy the `FIHSoccer` folder (`FIHSoccer.dll` and `fihsoccer_glow`) into `BepInEx/plugins/`.

## Settings

These live in `BepInEx/config/com.fabuleo8796.fihsoccer.cfg`:

| Setting | Default | What it does |
|---|---|---|
| Keys / Menu | X | Opens and closes the soccer menu |
| Soccer / DoubleJump | true | The double jump on the pitch |
| Soccer / FireEffects | true | Fire on fast balls |
| Soccer / FireSpeed | 16 | The ball speed (m/s) where the fire starts |
| Soccer / KickPower | 1.25 | How hard Flippy hits the ball |
| Soccer / FirePower | 1.3 | How much harder a fire shot flies than a normal hit |
| Soccer / PurplePower | 1.75 | How much harder a purple shot flies than a normal hit |
| Soccer / DoubleJumpPower | 1 | The double jump's strength |
| Bots / TeamSize | 2 | CPU players fill each team up to this size (0 off, 1, 2, 3) |
| Bots / Level | 1 | 0 Easy, 1 Normal, 2 Hard, 3 Pro |
| Bots / Look | Muddy | Muddy (the game's NPC) or Phone |
| Graphics / ClothNets | true | Real cloth goal nets |
| Graphics / UltraRealistic | true | The ultra realistic look |
| Soccer / Stadium | true | The stadium and the crowd round the pitch |
| Soccer / CrowdSounds | true | The crowd's murmur, oohs and roar |
| Home / SoccerHomeScreen | true | The FIH Soccer home screen (off: the classic menu) |
| Home / StartMatchWhenPlaying | true | After PLAY, start a match as soon as you're in the world |
| Home / QuickPlay | true | PLAY goes straight to the pitch (off: the game's save list) |
| Soccer / SoundVolume | 0.8 | Volume of the soccer sounds |
| Debug / Commands | false | For testing only: test commands from a file |

Made by Fabuleo8796.
