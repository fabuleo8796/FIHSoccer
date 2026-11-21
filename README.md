# FIH Soccer

**Soccer in Flipping is Hard.** A stadium floats in the sky next to the level, with a real ball you hit with Flippy, goals, a crowd of 6,000 fans and CPU players. Play solo, or host a match and invite your friends.

Made by **Fabuleo8796**. MIT licensed.

## Quick start

1. Install **BepInEx 6 (IL2CPP, bleeding edge build 755 or newer)** into Flipping is Hard.
2. Unzip `FIHSoccer-<version>.zip` into the game folder (the one with `Flipping is Hard.exe`). You end up with `BepInEx/plugins/FIHSoccer/FIHSoccer.dll` and `BepInEx/plugins/FIHSoccer/fihsoccer_glow`.
3. Start the game. After the intro, the main menu is the FIH Soccer home screen:
   - **PLAY**: solo, straight to the pitch against the CPU.
   - **HOST A MATCH**: a lobby right on the home screen. Invite friends, they pick a team and press READY, you press START and everyone loads into the stadium together.
   - **JOIN FRIENDS**: your Steam friends who are playing FIH Soccer, each with a JOIN button.
   - **TRAINING**: the basics, one drill at a time.

Everyone who plays together needs FIH Soccer, the same version.

## Controls

| Key | What it does |
|---|---|
| **B** | The soccer menu: start, teams, settings, lobby, invites (changeable in the config) |
| Space, then Space in the air | Double jump (on the pitch only, once per jump) |
| Backspace | Training: start the drill again |
| Esc | Closes the soccer menu |
| Any key or click | Skips the intro |

Everything else is Flipping is Hard's own controls: flip into the ball to hit it.

## What's in it

### Playing
- **Real ball physics.** The ball bounces off the boards, posts, crossbar and nets. The harder and faster you flip into it, the harder it flies. It's solid for Flippy: you can stand on it or pin it against a board.
- **Special shots.** A strong hit is a **blue shot**. A harder one is a **fire shot**, which flies harder and carries further. A fire-shot hit while you're in the air is a **purple shot**, which is super fast. Each one gets its own flame shell, and the crowd goes "ooh".
- **Flip resets**, as in Rocket League. Land on the ball with Flippy's underside in the air, and your double jump comes back (with a chime).
- **Double jump.** It's a strong fresh jump that keeps your speed and goes the way Flippy points.
- **Matches.** Red against blue, with a kickoff countdown, goals, the final result and a rematch. Matches last 3, 5 or 10 minutes, and the ball comes in three sizes (Normal, Big, Mega).
- **CPU players.** Bots fill each team up to 1v1, 2v2 or 3v3 around whoever plays, in four levels (Easy, Normal, Hard, Pro). They chase, shoot, dribble, head the ball, clear it, and keep goal with dives.
  - **Team kits:** on the pitch every player wears a red or a blue jersey instead of their body skin. Charms, hats, capes, faces and effects stay yours, and your skin comes back when you leave. Only looks: your saved skins are never touched.
  - They're **Muddy**, the game's own NPC, copied from your game while it runs: a **red Muddy** and a **blue Muddy** in their team's colour.
- **Training.** A goal, the double jump, blue, fire and purple shots, a flip reset and a fire goal. A card says what to do, and each drill moves on once you've done it.

### Playing with friends
- **HOST A MATCH** puts you on the pitch in a warm-up lobby: the ball is free, there's no clock and no CPUs, and goals don't count.
  - The soccer menu becomes your lobby screen. It shows your online friends with an **INVITE** button each (a real Steam invite, no overlay needed), and everyone in the lobby with a mark for who has FIH Soccer.
  - Nothing starts until you press **START MATCH**.
- **JOIN FRIENDS** lists your friends who are playing with FIH Soccer: who's hosting, how many players are in, and a JOIN button.
- **Joining.** Friends who join, or who accept your invite, land on the pitch and warm up. Your START puts everyone on their side for the kickoff.
- **After full time** everyone stays at the stadium for a REMATCH, or goes back to the lobby.
- **The connection.** Matches run on their own Steam peer-to-peer channel, separate from the game's own netcode. The host runs the CPU players for everyone.

### Look and sound
- **An intro** when the game starts, built from the live stadium: a light streak, the Fabuleo logo, a flash, and the title slamming down with the crowd roaring. Any key skips it.
- **A new home screen.** A live 3D pitch floats in the sky with a demo match behind the menu, a player card with your goals, matches, fire shots and wins, and key hints. CLASSIC MENU brings back the normal menu (for speedruns).
- **A whole stadium**, modeled in Blender: two tiers of steps, LED ribbons and screens, a roof ring, floodlights, dugouts and a floating rock under it all.
- **A crowd of about 6,000 fans** in 144 groups. They murmur, sway, stand up for attacks, jump when their team scores, do Mexican waves, and celebrate at full time.
- **Stadium daylight.** Near the pitch, the game's area colours (a late area tints everything red) give way to a clear midday look.
- **Graphics options (only your game).**
  - **Cloth nets**: real cloth goal nets.
  - **Ultra realistic**: shiny materials and reflections, bumpy grass, bloom, floodlight glow and crowd shadows.
- **Sounds.** Every sound is made by the mod itself (no recordings), with a stadium echo, and kept under the game's own volume.

## Settings

In the soccer menu (B), in SOCCER SETTINGS on the home screen, or in `BepInEx/config/com.fabuleo8796.fihsoccer.cfg`:

| Setting | Default | What it does |
|---|---|---|
| Keys / Menu | B | Opens and closes the soccer menu |
| Soccer / TeamKits | true | Everyone wears their team's red or blue kit on the pitch (charms, hats, capes and effects stay) |
| Soccer / DoubleJump | true | The double jump on the pitch |
| Soccer / FireEffects | true | Fire on fast balls |
| Soccer / FireSpeed | 16 | The ball speed (m/s) where the fire starts |
| Soccer / KickPower | 1.25 | How hard Flippy hits the ball |
| Soccer / FirePower | 1.3 | How much harder a fire shot flies than a normal hit |
| Soccer / PurplePower | 1.75 | How much harder a purple shot flies than a normal hit |
| Soccer / DoubleJumpPower | 1 | The double jump's strength |
| Soccer / Stadium | true | The stadium and the crowd |
| Soccer / CrowdSounds | true | The crowd's murmur, oohs and roar |
| Soccer / SoundVolume | 0.45 | Volume of the soccer sounds (0 = off) |
| Soccer / Intro | true | The intro when the game starts |
| Bots / TeamSize | 2 | CPU players fill each team up to this size (0 = off) |
| Bots / Level | 1 | 0 Easy, 1 Normal, 2 Hard, 3 Pro |
| Bots / Look | Muddy | Muddy (the game's NPC) or Phone |
| Bots / TeamColours | true | A red Muddy and a blue Muddy (off: his own purple) |
| Graphics / ClothNets | true | Real cloth goal nets |
| Graphics / UltraRealistic | true | The ultra realistic look |
| Graphics / StadiumDaylight | true | A clear midday look near the pitch |
| Home / SoccerHomeScreen | true | The FIH Soccer home screen (off: the classic menu) |
| Home / StartMatchWhenPlaying | true | After PLAY, start a match as soon as you're in the world |
| Home / QuickPlay | true | PLAY goes straight to the pitch (off: the game's save list) |
| Debug / Commands | false | For testing only. Leave off |

## Good to know

- **Your runs are safe.** PLAY uses a soccer save of its own, made the first time in an empty slot. HOST A MATCH uses the multiplayer save.
- **No game files are included.** Muddy's look is copied from your own running game, and the stadium, ball, crowd, textures and sounds are all made by this mod's own scripts.
- **A friend doesn't show up in JOIN FRIENDS?** Check that they have the same FIH Soccer version and are on the FIH Soccer home screen, and that your lobby is "Open To Friends" (HOST A MATCH sets that for you).
- **Something wrong?** `BepInEx/LogOutput.log` has a line for everything the mod does. Search it for "FIH Soccer".

## Building from source

- The plugin is plain C# (`src/`), built against the game's BepInEx interop DLLs with Unity's bundled Roslyn: `python tools/make_rsp.py fihsoccer bin/FIHSoccer.dll src`, then `csc @_private/fihsoccer.rsp`.
- The models, textures and stadium are made by Blender scripts. For example, `blender -b --factory-startup --python blender/model.py` rebuilds the models into `src/Resources`.

## Credits

- Code, models, textures and sounds: Fabuleo8796.
- Font: [Geist](https://vercel.com/font) (SIL Open Font License, included).
- Flipping is Hard is made by Elegant Horse Studios. This is a fan mod, not affiliated with them.
