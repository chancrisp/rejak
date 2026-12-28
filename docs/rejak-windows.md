# Play Jak 1 on Windows

Open `out/build/Release/bin/ReJak.exe` or your local ReJak shortcut. For a fresh checkout, start with [the Windows build](#building-the-windows-launcher). Select **Play** to start **Faithful**. In the pause menu, open Settings and confirm **Quit Game** to go back to the launcher. **Return to Title** keeps the game open. Save your progress first.

* **Faithful** keeps the original campaign and your current saves. New profiles start at 120 FPS with VSync off. Existing profiles keep their own settings.
* **Reimagined** is coming soon and can't be selected yet. So far it has [two Blue Eco platforms on Geyser Rock](rejak-reimagined-ideas.md#geyser-rock) and sharper terrain textures. It uses separate saves. New profiles start with 4× MSAA, a 150 FPS target, VSync off, an 18% stick deadzone and a non-inverted horizontal camera.

Enter starts the game from **Faithful** or **Play**. F1 opens the settings. Use Up/Down to pick a row, Left/Right to change it, and Enter to save or Escape to cancel. XInput controllers use the D-pad or left stick, A to confirm, X for settings and B to cancel. Frame-rate choices follow the game menu. MSAA depends on GPU support.

**Camera X** defaults to **Modern** for new profiles. Push the right stick right to look right. Select **Original** for the reversed direction. This also changes the camera keys. The mouse always looks the way it moves. Vertical input stays the same.

**Camera distance** adjusts the normal on-foot follow camera. Choose **Original**, **Far** (+15%) or **Farther** (+30%). Walls and authored camera regions can bring the camera closer. Save the setting before starting the game. Choose Original before opening the profile in an older build.

**Stick deadzone** defaults to 30% in Faithful. At 0%, the game still treats both keyboard and controller center values as neutral. A worn stick may need a higher setting.

**Smooth movement** is off by default. In Settings, turn it on for finer left-stick control when walking. The game scales the range outside the stick deadzone from zero to full speed. With a 30% deadzone, a 65% stick reading gives 50% movement input. The camera, triggers and button bindings stay the same. A 100% deadzone disables movement with this option on. Turn the option off and save before using a profile with an older build.

**Saturation** adjusts color intensity without changing resolution or texture detail. Drag the slider or use Left/Right. The background previews the change. Click **PS2** for a softer, PS2-inspired palette at 75%. At 0% the game is grayscale. At 100% it uses the default colors. Each mode saves its own setting. Before using a profile with an older build, set saturation back to 100% and save.

Once the game opens, click the title screen or press **Enter**. Choose **New Game**, then select an empty save slot. **Load Game** resumes an existing slot.

## Controls

| Action | Default keyboard and mouse control |
| --- | --- |
| Start or pause | Enter or Esc |
| Move | W A S D |
| Camera | Mouse, or I J K L |
| Jump | Space |
| Spin | E or left click |
| Punch | F or right click |
| Crouch or roll | Q or O |
| Look around or skip a supported cutscene | R |
| Show health and collectibles | 1 or P |
| Select a menu row | Mouse wheel, W/S or Up/Down |
| Adjust a value or choose yes/no | A/D or Left/Right |
| Select or confirm | Click the option, Enter or keypad Enter |
| Back out or cancel an edit | Right-click or Esc |
| Pause overview | Enter opens Options, Esc resumes |
| Freeze the game | ' |
| Take a screenshot | F2 |
| Toggle fullscreen | Alt + Enter |

To change a slider, click the setting, click a position on the bar, then click **Confirm**. **Cancel** restores the previous value.

Space still confirms in lists. On a controller, use the left stick or D-pad to move and adjust. On Xbox, A selects and X goes back. On PlayStation, Cross selects and Square goes back. From the pause overview, B or Circle opens Options. Press the pause button again to resume.

To change the controls, select **Controls** in the launcher or press **F4**. Use the arrow keys or a controller to pick a row and column, press Enter or A, then press the new key, mouse button or controller button. If another action already uses it, the two swap. Delete clears a control, Escape cancels, and **Defaults** restores the table above. Select **Save** to keep the changes.

The launcher reads controllers through the game program, so PlayStation and Switch controllers work here as well as Xbox ones. One layout applies to every controller. The sticks can't be reassigned.

The game shows the buttons of whatever was used last: keys and mouse buttons, or the names on an Xbox, PlayStation or Switch controller. It changes over during play, in both directions, and follows controls that have been reassigned. On Geyser Rock a new game names the basic controls one at a time. Turning off **Play hints** in the game hides them.

The mouse moves the camera around Jak, with no top speed, and it stays where you leave it. Walls bring it closer. On the Zoomer the mouse only turns it, up to about 45 degrees to either side. Using the camera keys or the right stick gives the camera back to the game.

**Mouse camera** and **Mouse speed** are at the bottom of the page. New profiles start with the mouse on. Older profiles keep their own controls until you change them. If J and L turn the camera the wrong way in an older profile, select **Defaults**.

The controls are saved in the mode's `input-settings.json`. The game's pause menu has its own list under the input options, which changes the same file for the connected controller. Debug Mode has a separate profile and keeps its own controls.

The shortcut opens `ReJak.exe` directly, without a console. You can pin this app to the taskbar. It uses the previously extracted game data in `out/jak1`. Keep the executable with its DLLs. If you move this checkout, recreate the shortcut pointing to the executable with no arguments. [Play ReJak.cmd](../Play%20ReJak.cmd) remains available for console diagnostics and missing-file checks.

To rebuild from a Windows x64 developer shell, run `cmake --build out/build/Release --target ReJak gk --parallel 4`. The [vector artwork](../game/assets/jak1/rejak.svg) has a [256px PNG](../game/assets/jak1/rejak.png) for SDL and a [multisize ICO](../game/assets/jak1/rejak.ico) embedded in the Windows executable.

## Debug Mode

Open **Debug Mode** from the launcher with **F3** or **View/Back** on a controller. Choose a level, a checkpoint, then **Launch**. Quitting the game returns to the launcher's original selection.

Once the checkpoint has loaded, press **.** (period) or click the right stick (**R3**) to open or close the developer menu. Select **ReJak** with **Space**, Xbox **A** or PlayStation **×**. Go back one menu with **F**, Xbox **X** or PlayStation **□**.

* To edit **Health** (1–3), **Orbs** (0–2,000) or **Power Cells** (0–101), hold the confirm button and tap Up/Down for steps of one or Right/Left for steps of ten. Release confirm to move between rows. Changing a total leaves individual mission and pickup records alone.
* Press confirm to toggle **Invincible** or an Eco color. Pick another color to switch, or select the active color again to turn it off.
* Choose **Travel → area → spot** to jump to any of the launcher's 68 checkpoints across 17 areas. Backing out leaves your current destination unchanged.
* **Retry spot** returns to your last Travel selection, or the launch point if you haven't traveled yet. It works even when a warp gate or cutscene changes the game's own checkpoint. After traveling, reopen the menu and press Down once to reach Retry.
* Both actions reset nearby actors and keep your current Orbs, Power Cells, Invincible and Eco settings. If you edited Health, each trip starts with the last value you set. Normal deaths still restore health, and Green Eco can heal you after arrival.

Choosing **Sandover Village → Warp gate** skips the Green Sage scene while that gate is your selected debug destination. To test the arrival again, use **ReJak → Retry spot**.

Debug Mode uses its own profile under `.rejak-debug`. It starts at the selected spot without importing campaign progress. Trophies and the compiler listener are disabled for the session. To resume your campaign, quit and select **Play** in your usual edition.

## Player data

Profiles live under `.rejak-player/OpenGOAL/jak1/` for Faithful and `.rejak-reimagined/OpenGOAL/jak1/` for Reimagined. The launcher never copies saves between editions. This PC uses keyboard input, Discord Rich Presence off and a 120 FPS target at 2560×1440 for Faithful. For a 60 Hz display or a slower PC, try **Faithful → Settings → 60 FPS**.

### Local trophies

Select **Trophies** in the launcher (F2 or controller Y). Click a trophy or use Up/Down to see its illustration, tier and unlock requirement. A cup marks an earned trophy and a padlock marks a locked one. Change pages with Left/Right, Page Up/Page Down, the on-screen arrows or the mouse wheel. Select **Back**, press Escape or use controller B to return. Reopen the list to refresh it.

Each edition has all 39 trophies from the [Jak 1 PS3 list](https://www.truetrophies.com/game/jak-and-daxter-the-precursor-legacy-v3/trophies), with 22 bronze, 12 silver, four gold and one platinum. Unlocks appear one at a time for four seconds in the upper right. The original ReJak sound effect follows the game's effects volume.

Reach each collectible total in one playthrough. Spent Orbs count. Collecting the same Power Cell or Scout Fly twice counts only once.

For missions, **pick up the reward Power Cell** as described in the [HD trophy guide](https://www.playstationtrophies.org/forum/topic/133305-jak-and-daxter-the-precursor-legacy-hd-trophy-guide-amp-road-map/). Some rewards require returning to the person who gave you the task. The four Zeppelin cells can be collected in any order in the same playthrough. The final boss awards **Battle Hardened** when you collect white Eco. Earn all 38 other trophies across any slots **in the same edition** for **Top of the Heap**.

| Trophy | Cup | When it unlocks | Optional icon |
| --- | --- | --- | --- |
| Power Lunch | Bronze | 25 Power Cells | `power-lunch.png` |
| Power Chords | Silver | 50 Power Cells | `power-chords.png` |
| Maximum Power! | Gold | 101 Power Cells | `maximum-power.png` |
| The Orbist | Bronze | 100 Precursor Orbs | `the-orbist.png` |
| The Orberator | Silver | 1,000 Precursor Orbs | `the-orberator.png` |
| The Super Orberator | Gold | 2,000 Precursor Orbs | `the-super-orberator.png` |
| Buzzin' | Bronze | 28 Scout Flies | `buzzin.png` |
| Buzzed | Silver | 49 Scout Flies | `buzzed.png` |
| Totally Buzzed Out! | Gold | 112 Scout Flies | `totally-buzzed-out.png` |
| Open Sez Me | Bronze | Finish opening the Geyser Rock Precursor door with Blue Eco. | `open-sez-me.png` |
| Yee Haw! | Bronze | Herd the Yakows into their pen | `yee-haw.png` |
| Hand Over Fish | Bronze | Catch 200 pounds of fish | `hand-over-fish.png` |
| Gimmee That! | Bronze | Recover the pelican's Power Cell | `gimmee-that.png` |
| Eggs Over Hard | Bronze | Push the Flut Flut egg off the cliff | `eggs-over-hard.png` |
| Pop Goes the Lurker | Bronze | Destroy the Balloon Lurkers | `pop-goes-the-lurker.png` |
| Tonight's Featured Event | Bronze | Win the Misty Island arena fight | `tonights-featured-event.png` |
| Zoom! | Bronze | Reach the end of Fire Canyon | `zoom.png` |
| Purple Pain | Bronze | Clear the purple Precursor rings | `purple-pain.png` |
| I Got The Blues | Bronze | Clear the blue Precursor rings | `i-got-the-blues.png` |
| Twist and Shout | Bronze | Survive the Boggy Swamp ambush | `twist-and-shout.png` |
| Hungry? | Bronze | Protect Farthy's snacks | `hungry.png` |
| Zoom Zoom! | Bronze | Win the Mountain Pass race | `zoom-zoom.png` |
| It's Dark in Here | Bronze | Survive the Snowy Mountain cave | `its-dark-in-here.png` |
| Zoom, Zoom, Zoom! | Bronze | Reach the end of the Lava Tube | `zoom-zoom-zoom.png` |
| Set Me Free! | Bronze | Free the Red Sage | `set-me-free.png` |
| No, Set Me Free! | Bronze | Free the Blue Sage | `no-set-me-free.png` |
| Hey, Set Me Free! | Bronze | Free the Yellow Sage | `hey-set-me-free.png` |
| Set Me Free Already! | Bronze | Free the Green Sage | `set-me-free-already.png` |
| Black Thumb | Silver | Defeat the Dark Eco Plant | `black-thumb.png` |
| Shiny Happy Steeples | Silver | Reconnect the Eco beams | `shiny-happy-steeples.png` |
| Catch as Catch Can | Silver | Catch the flying Lurkers | `catch-as-catch-can.png` |
| Green Thumb | Silver | Cure the infected plants | `green-thumb.png` |
| Speedy Fast | Silver | Beat the Gorge record time | `speedy-fast.png` |
| The Lead Zeppelin | Silver | Collect all four Zeppelin tether cells | `the-lead-zeppelin.png` |
| De-Klawwed | Silver | Defeat Klaww | `de-klawwed.png` |
| Kerblamm! | Silver | Destroy the Dark Eco crystals | `kerblamm.png` |
| It's Cold Out Here | Silver | Stop all 3 glacier troops | `its-cold-out-here.png` |
| Battle Hardened | Gold | Pick up the white Eco in the final battle | `battle-hardened.png` |
| Top of the Heap | Platinum | Earn the other 38 trophies | `top-of-the-heap.png` |

Unlocks persist across slots in each edition's `trophies` folder, separate from the save banks and Faithful save backups. Loading an old save grants nothing retroactively. If you already passed a milestone, you can earn it on another slot. The launcher reads the numbered markers without changing them or opening your saves. Earned trophies stay local to this PC. There is no PSN connection.

Each notification shows an original ReJak illustration and a small cup beside the title. To use your own artwork, put any of the PNGs listed above in the edition's `trophies` folder and restart the game. You can also replace individual cups with `bronze.png`, `silver.png`, `gold.png` or `platinum.png` and the sound with `unlock.wav`. Leave the numbered `.trophy` files in place.

Use square PNGs from 16 to 1024 pixels and a mono or stereo WAV up to three seconds at 8–192 kHz. Each file can be up to 2 MiB. Missing or unreadable files fall back to the [ReJak artwork and sound](../game/assets/jak1/trophies). If neither copy of an illustration loads, the cup takes its place.

### Faithful backups

The Windows launcher checks the whole Faithful `saves` folder before play and after the game exits. Changed files produce a verified snapshot under `.rejak-player/backups/jak1-saves-*`. Identical snapshots are skipped. A failed backup before launch stops play so you can check available space, file locks and folder permissions. A post-game error leaves the saves in place. Ignore any `incomplete-*` folders.

Backups stay on this disk and never expire automatically. Keep a separate copy for drive failure. A copy can preserve an already damaged save. Use regular local files and keep unrelated data out of the saves folder. The launcher refuses links, cloud placeholders, more than 512 entries or over 32 MiB. A full set of eight banks takes about 528 KiB. Direct game launches bypass these checks.

To restore a snapshot, close the game and launcher. Rename the current `.rejak-player/OpenGOAL/jak1/saves` folder to a unique spare name. Copy the chosen complete `jak1-saves-*` folder into `.rejak-player/OpenGOAL/jak1/` and rename the copy to `saves`. Keep both original folders until you confirm **Load Game** opens the intended slot. Mixing individual bank files can cause a newer bank to take precedence.

## Building the Windows launcher

Use an x64 Developer PowerShell with the [Windows build tools](setup/system/windows.md) and the .NET 10 SDK. From the project root, configure the Release build and compile the native tools. ReJak is a separate target that the default build skips.

```powershell
task gen-cmake-release
task build-release
cmake --build out/build/Release --target ReJak --parallel 4
```

Build the launcher and run its checks.

```powershell
dotnet build launcher/ReJak.Launcher.csproj -c Release -p:NuGetAudit=false
dotnet run --project launcher/tests/EditionChecks.csproj -c Release -p:NuGetAudit=false
dotnet run --project launcher/tests/BackupChecks.csproj -c Release -p:NuGetAudit=false
dotnet run --project launcher/tests/TrophyChecks.csproj -c Release -p:NuGetAudit=false
dotnet run --project launcher/tests/MenuSoundChecks.csproj -c Release -p:NuGetAudit=false
dotnet run --project launcher/tests/SetupChecks.csproj -c Release -p:NuGetAudit=false
```

Open `out/build/Release/bin/ReJak.exe`. The first time, choose **Browse** and pick an ISO of your own Jak 1 disc. The launcher checks the disc, copies it and builds the game. This needs 4 GB of free space. You can also [extract the disc by hand](../OPENGOAL.md#extract-assets).

After changing the GOAL code, compile the game again.

```powershell
& .\out\build\Release\bin\goalc.exe --game jak1 --disable-ansi -c '(mi)'
```

To check **Quit Game** input handling, run the following in an x64 Developer PowerShell on an active Windows desktop. The test briefly focuses an offscreen launcher window, sends it keyboard messages and simulates a controller. It checks that a held button cannot start another session and that a new press works immediately. It never launches the game or opens your saves.

```powershell
dotnet run --project launcher/tests/LauncherInputChecks.csproj -c Release -p:NuGetAudit=false
```

Run `python launcher/prepare_sounds.py` from the project root to regenerate the four launcher effects from your extracted `iso_data/jak1/SBK/COMMON.SBK`. The WAV files stay local in `out/launcher/sounds`. The launcher can run silently without them.

The native executable opens `out/launcher/ReJak.Launcher.exe` when started without arguments. The picker starts the native game with an explicit profile and game arguments. If the picker is absent, the native executable boots Faithful directly. The console script also bypasses the picker. Keep the launcher output and its .NET runtime files together.

The developer folder `goal_src/user` is optional. If it is absent, the runtime uses `unknown` for the debug username. To check this behavior in a fresh directory without opening the game, run the following from the project root.

```powershell
cmake --build out/build/Release --target rejak-startup-test --parallel 2
& .\out\build\Release\bin\rejak-startup-test.exe "out/startup-check-$([guid]::NewGuid())"
```

Reimagined is locked in the launcher. To work on it, remove `IsEnabled="False"` from its button in [MainWindow.xaml](../launcher/MainWindow.xaml) and rebuild the launcher. It passes `-reimagined` after `--` to enable the [Geyser Rock platforms](../goal_src/jak1/levels/training/rejak-relay.gc). Rebuild the launcher, runtime and `TRA.DGO` together. Faithful and the debug checkpoint picker leave the platforms off.

The separate `--reimagined-terrain` option before `--` enables the optional path in [tfrag3.frag](../game/graphics/opengl_renderer/shaders/tfrag3.frag). It reconstructs close texture samples, adds a small amount of texture-aligned grain and contrast, then fades back to the usual filtering with distance. It skips tiny textures and backs off near transparency. Launch Faithful to return to the original filtering. To compare the two editions, match the FPS and MSAA settings first.

The launcher pictures in [launcher/Art](../launcher/Art) and the README cover come from in-game screenshots. To replace them, run `python launcher/prepare_scenes.py FAITHFUL.png REIMAGINED.png MENU.png` with three clean 16:9 captures and rebuild the launcher. The script makes the Reimagined picture gray. It needs Python 3.14, Pillow and the game lettering. The ReJak wordmark can be rebuilt with `python launcher/draw_wordmark.py`.

The lettering and frame come from your own disc and stay local in `out/launcher/scenes`. The launcher makes them during setup. To regenerate them, run `python launcher/prepare_menu.py` after extracting Jak 1.

The launcher draws the original 24-pixel font from the extracted game. The menu preparation script reconstructs each glyph at four times its original size and keeps the spacing in game units. The 820×302 ReJak wordmark contains its own painted highlights and hard shadow. The Windows app icon is independent. After changing the wordmark, regenerate the PNG and rebuild the launcher. After changing the font generator, regenerate the private menu images and restart the launcher.

Debug Mode also uses `out/launcher/scenes/DebugLettering.png` from `python launcher/prepare_menu.py`. This 1024×2048 font sheet keeps the original menu layout and uses the larger game lettering for letters and digits. Restart the game after generating it. If the sheet is missing, the game falls back to the original small font. Ordinary play uses the original fonts.

### Making the download

Run `launcher/package.ps1` in an x64 Developer PowerShell. It builds a copy of the game that needs no other software and writes `ReJak.zip` to a new folder under `out/package`. Nothing is uploaded.

The zip holds the game program, the launcher with .NET, the Jak 1 project files and the licenses. The script stops if it finds disc files, saves, your Windows or Git name, or a program that won't start by itself.

A downloaded copy keeps its profiles in `%APPDATA%\ReJak`, so deleting or replacing its folder leaves the saves alone. Debug Mode's profile stays in `data/.rejak-debug`. To update a copy, unzip the new version over it. The launcher then rebuilds the game from the disc data already there. A copy in a new folder asks for the ISO again.

## Local verification

Screenshots, logs and test saves linked under `out/` are available only in the checkout where the tests ran.

### Controls · December 27, 2026

New profiles use the Modern camera, but the default camera keys were made for the original inverted one, so J looked right and L looked left. The mouse was off. Both are fixed for new profiles, and Left Alt no longer opens the developer overlay outside Debug Mode.

The [profile checks](../launcher/tests/EditionChecks.cs) cover assigning, swapping, clearing, damaged files, key codes and older profiles. All 33 passed. The [controller test](../test/rejak/test_gamepad_input.cpp) confirms that a new controller starts with the saved layout.

The mouse used to be turned into right stick input, which limited how fast it could turn and then eased into place. It now moves the camera around Jak directly.

The first build of this failed in play. Loading a profile without a mouse speed set the speed to 0 and saved it, the mouse was ignored while Keira talked, and looking up or down threw the camera away from Jak. A saved speed of 0 is now put back to 100%. The fix was tested by sending mouse movement to the running game at 120 FPS on Geyser Rock and in Sandover Village, Spider Cave and the Lost Precursor City, on the Zoomer and the Flut Flut, in first person, and across a pause.

The controller test follows a player between the keyboard, the mouse and simulated Xbox, PlayStation, Switch and unbranded controllers. A small nudge of the mouse or a worn stick doesn't change the prompts. All 79 of its checks passed. Screenshots of the running game confirmed the prompts for the keyboard and an Xbox controller, a change from one to the other during play, and the hints in English and French.

The package was installed from the disc image into an empty folder. Five starts and exits of the final build closed normally. With the debug console attached, two test runs restarted instead of closing, because the console asks for a restart when it disconnects. This can't happen in normal play. How the mouse feels, and real PlayStation and Switch controllers, still need a hands-on test.

### First-time setup and download · December 27, 2026

The [setup checks](../launcher/tests/SetupChecks.cs) use small made-up discs and a stand-in importer. All 18 passed. They cover wrong and damaged discs, cancelling, interrupted rebuilds, protected folders and updates.

A scripted run then used the finished zip in a hidden, muted window. It unzipped ReJak to a folder with spaces and accents in its name, picked a USA disc image through the file window and waited for the import. Faithful started, reached the title logo and closed normally. The next start went straight to the menu. The import took 34 to 66 seconds, depending on how busy the PC was. The finished copy uses about 3.7 GB.

Other runs started Debug Mode, confirmed that Reimagined can't be selected and replaced a copy with a newer version. Closing the launcher halfway through that rebuild was safe. The next start finished the job. Discs from other regions, other PCs and the warning Windows may show for an unsigned download remain untested.

### Crowded collisions · December 27, 2026

Precursor Basin has a group of eight Dark Eco crates that can explode together. The blasts overlap each other, which filled most of the game's 32 contact slots and dropped some of the contacts with Jak. The list now holds 64.

The [collision test](../test/goalc/source_templates/with_game/test-touching-list.gc) puts eight blasts around one actor and counts what each one receives. The old limit passed 7 of the first 15 checks. Every pair also needs contact points from a shared pool, so four more checks fill the list with 64 pairs of two-part objects. The pool ran out on one of them and now holds 128 points instead of 64. All 19 checks pass. Two isolated Zoomer runs then drove the same route from the same save. The first dropped 116 contacts. The second peaked at 35 pairs and dropped none, and damage and respawning still worked.

### Animation transitions · December 27, 2026

During the Boggy Swamp ambush, enemies could run out of animation channels as they turned and jumped. The game now finishes the oldest transitions first to leave room for the next pose. It keeps the existing channel limits.

The [animation test](../test/goalc/source_templates/with_game/test-animation-blends.gc) covers single and grouped poses, replacing an unused group and rapid movement changes. All 24 checks passed. Two isolated runs from the same save cleared the ambush and collected its Power Cell. The original run logged ten failed blends. The second run made room for nine transitions and logged no failures.

### Geyser Rock and voice playback · December 27, 2026

Scripted controller checks in a hidden, muted Windows build covered the [Blue Eco platforms](rejak-reimagined-ideas.md#geyser-rock) at 60, 120 and 150 FPS. Landing without Blue Eco left both platforms still. With a charge, each ride, the jump across and the walk-away reset worked. The rise took about 1.25 seconds and the descent took 1.5 seconds. Faithful kept the original ground, including with terrain detail enabled separately and with the previous runtime. All seven launches ended through Quit Game with unchanged save banks.

The voice player used to look for `SAGWAD` before opening `VAGWAD` on some requests. The unused lookup produced misleading missing-file errors. A test with simulated file access and playback sent 768 requests across six languages. The fix removed all 12 extra lookups and preserved the play, queue and stop calls. The test did not play sound through the speakers.

### Launcher menu sounds · December 26, 2026

Windows sometimes returned the launcher's audio buffers in batches more than 30 ms apart. With only three 10 ms buffers, playback could run out in the middle of a single sound. The launcher now queues up to eight blocks, combines identical cues waiting for the same start, and fades old voices when the mix is full. A new sound that overlaps another can wait behind up to 80 ms of queued audio. The device closes after five idle seconds.

The [silent mixer checks](../launcher/tests/MenuSoundChecks.cs) use synthetic samples and a 50 ms delay between completions. Repeating the check with the old queue depth reproduced the failure. On this PC, a separate Windows test sent 42 inputs through the launcher, including quick settings changes and menu navigation. It found 41 mid-sound queue underruns before the change and zero on the repaired run. All four single cues matched their source samples. Idle reopening and recovery from a deliberately paused test stream also passed.

Three runs of the same 42 inputs on the final launcher showed no empty queues or clipping. One run paused for 463 ms between initial writes while Windows still reported two blocks pending. The test inspected each block and sent silence to the device. It did not measure speaker output or guarantee a specific startup latency. The four private WAV files are unchanged.

### Debug Mode · December 26, 2026

The Release launcher passed 25 edition checks, the backup and trophy suites, and 244 window checks with keyboard input, simulated XInput and mouse hit testing. All 68 selectable IDs matched campaign checkpoints. The native trophy suite passed 664 checks, including the debug lock for all 39 trophies and the refusal of hard-linked saves.

The first round of muted Windows tests loaded 22 distinct checkpoints across all 17 areas. Starting positions matched the game data within 2 cm. At 2560×1440, the [updated developer menu](../out/faithful-debug-mode/runs/beach-hd2/dev-menu-native.png) and [full counters](../out/faithful-debug-mode/runs/fort-width/counters-native.png) stayed inside their panels. Normal Play reached the title without the debug font or menu.

At Sandover, each Eco switch applied the correct charge on the first frame back in play. Turning Eco off cleared the charge. Retry restored the launch point without adding a death or clearing the edited totals. Debug sessions wrote no trophy markers, and all 12 protected profile and save files matched their starting hashes. One launcher test stopped before mute confirmation and passed on rerun.

**Checkpoint follow-up.** All 46 remaining spots passed both launch and **Retry spot** with scripted input at a 120 FPS cap. The [local results](../out/faithful-checkpoint-pass/coverage.csv) record all 68 starts across two builds. The rebuilt game covered 23 spots, including all five warp gates. The tests checked the requested point and its coordinates at each spawn, then checked for visible gameplay and control. A warp or cutscene can change the active continue point after arrival.

In two separate runs, using **Retry spot** during the Sage scene at Sandover's gate left the screen black. The longer run stayed black for over eight seconds. On the corrected build, retrying during the warp and again after walking away returned the player to the gate both times. Jumping worked after each arrival. The nearby hut and normal title startup also passed.

**In-game Travel.** The new launcher check matches all 68 menu entries to their area, name, order and checkpoint ID. Nine completed scripted runs across two builds covered 24 trips to 22 distinct spots in all 17 areas and 11 retries. Every spawn was within 2 cm of its checkpoint. Checks included leaving a warp gate, interrupting the Citadel intro, remounting the Lava Tube Zoomer and backing out of a different area at 4:3. Leaving Sentinel Beach for Spider Cave twice exposed an animation unlink error. Releasing abandoned animation buffers before unloading the level cleared the error on the repeat route.

One [Fire Canyon capture](../out/faithful-travel/runs/first120/scene1282-2560x1440.jpg) showed the ambient sound diagnostic `AS: UNKNOWN ID` at Canyon end after visiting Misty Island. Movement worked. The cause and audible impact remain unverified.

Two earlier runs reached the test time limit. A third crashed after several new trips interrupted unfinished loads. On the final build, all four attempts to open the menu during a spawn were ignored. The same five-stop input sequence then reached Snowy Mountain, though load times differed. At 60 FPS, a second round of edits carried 1 health, 11 Orbs and 20 Power Cells through Travel and Retry. Normal Play entered the title sequence without the debug menu. All 16 protected files matched their original hashes. Testing used muted scripted inputs and isolated profiles. Audio transitions and the remaining 46 in-game destinations still need hands-on checks.

One Spider Cave run hit the time limit and passed on rerun. Interrupting the Citadel intro produced a ground lookup warning at the cutscene position in seven runs. Each returned to the selected spot and accepted a jump. No debug session wrote a trophy marker. All 16 protected profile and save files were unchanged. These checks did not cover physical controller feel or full mission progression.

### Faithful · December 24, 2026

The Release builds of ReJak, gk, the GOAL game data and the launcher succeeded. The launcher passed 15 settings and launch checks plus 14 backup checks. The real shortcut opened Faithful with 120 FPS selected. An isolated copy of the launcher ran the Release executable through the title at 2560×1440, returned on exit and kept one verified snapshot for an unchanged save. A stripped-down test folder initially failed during startup. The test succeeded with the full project directories available. Standalone packaging remains unverified.

A separate instrumented build used scripted pad input and isolated profiles to start a new game, skip part of the intro, move, jump, spin, pause and resume at Geyser Rock. A backup of the newly created save was copied to an empty profile and loaded back into Geyser Rock. The bank matched byte for byte. The in-game frame-rate menu displayed 120 between 100 and 150. The player shortcut never runs this test client.

The game uses 300 ticks per second. At 120 FPS the game now alternates two and three ticks instead of losing half a tick each frame. Particle movement uses the fractional step directly. The real-time clock advances independently during pause.

Matched movement samples after loading the same test save on a Ryzen 7 7700X and RTX 5070 Ti at 2560×1440, 239.97 Hz, VSync off, MSAA off, approximately 12 seconds each. Loading and screenshot capture were excluded. Swap intervals describe the renderer and do not measure monitor latency.

| Target | Rendered FPS | 95th percentile swap interval | Longest interval | Game ticks per second |
| --- | ---: | ---: | ---: | ---: |
| 60 | 59.96 | 16.79 ms | 22.56 ms | 300.20 |
| 120 | 119.79 | 8.43 ms | 13.32 ms | 301.14 |

The game clock stopped during pause in both runs. The engine still compensates for long frames, which explains the small difference from 300 ticks per second. A separate new-game sample at 120 measured 119.55 FPS and 301.95 ticks per second. Raw logs, timing files and test captures are local under `out/faithful-120/`. The scratch launcher check contains directory junctions to project data. Keep it private and avoid following those junctions when handling test output.

This first pass did not reproduce the missing sky texture warning or particle queue overflow. It did find a missing `sage-intro-sequence-b` stream and early animation binding errors. The measurements above predate the timing and intro changes below.

### Overnight follow-up · December 24–25, 2026

**Intro.** The first uninterrupted 120 FPS run logged 157 requests for the nonexistent `SAISB.STR`. [Sequence A](../goal_src/jak1/levels/village1/sequence-a-village1.gc) now skips that speculative request on PC. [Sequence B](../goal_src/jak1/levels/misty/sidekick-human.gc) still loads its own animation. Uninterrupted new games at both 60 and 120 FPS reached Geyser Rock with zero failed requests for that stream.

Six messages remain in each new-game run. Three animations in the first streamed chunks fail to link and later unlink. The relevant art groups belong to Misty Island and the intro level. Both are requested at the start of their respective sequences, with the characters coming on later. This load order may explain the messages. They remain visible in the logs, and reaching training alone cannot establish that every animation played correctly.

**120 FPS timing.** [The display loop](../goal_src/jak1/engine/draw/drawable.gc) now carries the fraction of a frame between swaps. A late frame followed by a short one can use two steps instead of three. It splits the wrapping timer into blocks of 78,125 counts, exactly 16 display intervals each, to keep arithmetic within the compiler's 32-bit division range. Changing away from 120 clears the remainder. Other frame rates retain the original lag calculation.

Across the same 330-second section of the intro, the real-time counter went from 301.184 to 299.971 ticks/s. It gained 1.30 seconds before the change and lost 0.03 seconds afterward. The final unskipped run reached training about six minutes after confirming the slot. A separate test called the compiled GOAL function directly and compared it with a 64-bit reference for 100,133 inputs, including timer wraparound and long stalls. All matched. That checks the arithmetic. It does not exercise Windows sleep and resume.

The following checks used the same PC at 2560×1440 with VSync off. A separate Release test client scripted input at the pad interface and silenced the output buffer after the game processed sound. It logged frame counters, renderer swap times and screenshots under `out/rejak-overnight/`. Each run had its own profile. In the pause samples, the real clock continued while game time stayed still.

| Geyser Rock test | Sample | Average FPS | 95th percentile swap interval | Game ticks/s |
| --- | ---: | ---: | ---: | ---: |
| Jump and spin before timing change | 150.53 s | 119.66 | 8.49 ms | 300.055 |
| Jump and spin after timing change | 150.44 s | 119.72 | 8.44 ms | 299.977 |
| Switch from 120 to 60 in the menu | 6.82 s | 59.95 | 16.84 ms | 299.727 |
| Return to 120 in the menu | 11.99 s | 119.74 | 8.42 ms | 300.012 |
| Original filtering, 4× MSAA at 120 | 11.99 s | 119.67 | 8.43 ms | 299.974 |
| Reimagined, 4× MSAA at 120 | 11.99 s | 119.55 | 8.45 ms | 300.128 |
| Reimagined, 4× MSAA at 150 | 11.99 s | 149.34 | 6.79 ms | 299.173 |

**Reimagined.** The [local comparison](../out/rejak-overnight/terrain-comparison.png) shows unscaled crops at 120 FPS and 4× MSAA. Grass and wood grain change most up close. Weather and lighting differed slightly between runs. The FPS cap limits what these samples can tell us about GPU cost. The preview activated only in the requested runs. A separate CPU reference test passed 170 sampling checks.

**Faithful progression.** The launcher's backup routine captured the bank from the new 120 FPS game. A fresh profile restored that copy. Scripted pad inputs with visual checks broke a chest, collected green eco, climbed a ledge and crossed the spikes to complete **Find the Cell on the Path**. The game autosaved to the alternate bank. A second snapshot matched both 67,584-byte files byte for byte. Repeating the capture without changes produced no duplicate. Two independent restores showed the completed task, one Power Cell and three orbs at [60 FPS](../out/rejak-overnight/clock-restore-progress60/9.png) and [120 FPS](../out/rejak-overnight/clock-restore-progress120/9.png).

A [second playthrough of that task](../out/rejak-overnight/clock-restore-route60/51.png) started from the earlier snapshot at 60 FPS and autosaved with one Power Cell and five orbs. Shorter pauses between inputs put a jump during the tutorial camera sequence. The route needed steering corrections, so these runs verify that the task is achievable at both rates. They cannot establish identical jump timing.

**Open hitch.** On the 60 FPS replay, the detected display count went from three to four and back to three. The longest gaps between swaps were 6.41 and 4.07 seconds around those changes. Gameplay recovered and the autosave succeeded. The table above covers separate steady samples. For a follow-up, time the [display event handler](../game/system/hid/display_manager.cpp) separately from driver and swap waits when reproducing a monitor connection change.

**Build and checks.** The Windows Release targets and launcher built, and the GOAL rebuild completed all 546 targets. The launcher passed 16 edition checks and 14 backup check groups. All 17 muted sessions shut down cleanly, using about 57 minutes of GPU test time in total. All eight files in the two real profiles matched their original SHA-256 hashes. To inspect the local test evidence from the project root, run these read-only commands.

```powershell
python out/rejak-overnight/measure.py before-soak120 after-soak120 final-switch120
python out/rejak-overnight/measure.py final-pair-standard-msaa4 final-pair-preview-msaa4 final-preview-msaa4-150
python out/rejak-overnight/measure.py new-fixed60 new-final120 clock-restore-route60 clock-restore-route120 clock-restore-progress60 clock-restore-progress120
python out/rejak-overnight/audit.py new-fixed120 new-final120 after-soak120 final-switch120
```

The scripts, instrumented clients, test profiles and captures are private local output. The normal launcher runs the regular game. The sky texture warning and particle queue overflow did not recur in these tests. Still open are physical controller feel, listening for dialogue and music sync, later areas, long sessions and full campaign progression. A useful next check is to finish Geyser Rock, travel to Sandover Village and return after a save and reload.

### Faithful progression and monitor handling · December 25, 2026

**Resume point.** The isolated [Geyser Rock checkpoint](../out/faithful-village/island120/46.png) has two Power Cells, all seven Scout Flies and three orbs. It is under `out/faithful-village/island120/.rejak-player/backups/`. The launcher backup code captured both banks and skipped a duplicate. A separate profile restored both banks byte for byte. Its [pause screen](../out/faithful-village/cliffs120/38.png) confirmed both cells and seven flies after collecting additional orbs. The ten orbs in that image are session progress. The backup still has three. Both real player profiles matched all eight original files.

Both runs used 120 FPS, scripted pad inputs and muted output. The first ran continuously. The second stopped rendering between input sequences for screenshot review. The clients were open for 33 minutes combined, including 13 minutes of recorded idle time. Do not use the second run for frame pacing, audio sync or time-sensitive comparisons.

**Sandover Village checkpoint.** At the 120 FPS cap, scripted controller input opened the Blue Eco door, collected the third cell and climbed the tower for the [fourth cell](../out/faithful-sandover/play/s5/shots/15.png). The [warp](../out/faithful-sandover/play/s5/shots/18.png) led to the Green Sage's hut. The fourth-cell autosave still resumes on Geyser Rock. After the arrival scene, a manual save in slot 1 changed banks and advanced the save count from 5 to 6 while the autosave count stayed at 4.

A fresh process loaded a byte-identical copy of both banks in a separate profile. Jak [resumed in Sandover](../out/faithful-sandover/play/s6/shots/1.png) and responded to movement. The latest save has all four Geyser Rock tasks complete, four Power Cells, seven Scout Flies, 28 orbs and the continue point `village1-hut`. Both personal profiles were unchanged. See the [run notes](../out/faithful-sandover/play/README.md) and [isolated save](../out/faithful-sandover/play/saves-sandover-manual/). To check the reload profile locally, run `python -B out/faithful-sandover/neon/check_jak1_save.py out/faithful-sandover/play/s6/.rejak-player --require-village-save` from the project root.

The test was muted. Physical controller feel, audio, a return trip and village missions remain untested. Scripted pauses and loading screens make this run unsuitable for judging steady frame pacing.

**Display changes.** The [display manager](../game/system/hid/display_manager.cpp) now publishes the active monitor index with the corresponding monitor list, replaces old resolutions after a successful query, retains the last usable list on an empty query, checks invalid indices and frees the SDL arrays. The [OpenGL loop](../game/graphics/pipelines/opengl.cpp) can log slow polling, rendering and swap calls separately. Set `REJAK_DISPLAY_TIMING=1` in the launching process to enable diagnostics. It is off by default.

The Windows Release targets rebuilt successfully. Sixteen mocked display cases passed with diagnostics off and again with them on. The independent failure cases also kept the correct active monitor and retained resolutions on a zero-mode response. [Mock results](../out/faithful-village/qa0.txt) and [independent checks](../out/faithful-village/review0.txt) are local. We did not change any monitor settings. During the first continuous test, Windows reported a fourth display without intervention. This was before the final display fixes. The longest gap between swaps was 9.12 seconds. The handler measured 6.90 seconds from the previous frame checkpoint to event delivery, then 2.29 seconds inside the fullscreen mode query. That query is a measurable contributor. We have not reproduced the event on the final build or established a reduction. From seconds 40–980 of this run, including captures and stalls, the renderer averaged 117.68 FPS with an 8.56 ms 95th-percentile swap interval. See the [timing log](../out/faithful-village/island120/game.log).

**Intermittent event stall.** A separate 120 FPS Sentinel Beach test spent 2.204 s inside `SDL_PollEvent`. The game clock advanced from tick 403 to 1070 between input samples, skipping a scripted jump at tick 685. A 479 ms buffer swap followed. No display change or controller refresh was logged during the pause. Five follow-up runs with extra timing inside SDL did not reproduce the long poll. One had three shorter frame delays (13–16 ms) and was excluded from the fixed-rate comparison. The cause of the long poll remains open. The extra SDL timers were limited to a local test build.

### Faithful display and movement checks

The Windows Release build skips fullscreen mode enumeration for unrelated display changes when the active display and mode are unchanged. In a [mock test](../out/faithful-perf/display-1.log) with a 200 ms enumeration delay, six unrelated hotplugs went from six queries to zero. The test also covered active display replacement and failed lookups. No monitor settings were changed. The earlier delay before event delivery remains unexplained.

Two [muted Sandover tests](../out/faithful-perf/play/runs/smoke1/report.md) used isolated copies of the same save, scripted pad input, 2560x1440, 120 FPS cap, VSync off and no MSAA. At a 30% deadzone, a 30.47% stick reading produced 30.47% movement input by default and 0.67% with Smooth movement. Both runs matched the expected magnitudes and directions across 11 inputs. These are computed input values, not character velocity or physical controller latency.

The stationary samples lasted about eight seconds each. Default and Smooth movement averaged 118.17 and 118.57 swaps per second with longest intervals of 23.68 and 28.15 ms. These short samples cannot establish a sustained 120 FPS or a performance difference between the two input settings. Both save copies and the personal profiles were unchanged.

### Controller response and vibration

The game now retains a gamepad button or trigger tap that starts and ends between pad reads. A finished tap appears for one read, then releases. Taps older than 100 ms are discarded so a loading stall cannot replay them. Repeated taps of the same button between two reads still count as one. Held inputs, stick scaling, bindings and deadzones keep their existing behavior.

From the project root in a Windows developer shell, run the [virtual controller test](../test/rejak/test_gamepad_input.cpp) with a fresh scratch directory.

```powershell
cmake --build out/build/Release --target rejak-gamepad-test --parallel 4
& .\out\build\Release\bin\rejak-gamepad-test.exe "out/gamepad-check-$([guid]::NewGuid())"
```

The test uses SDL virtual devices and a hidden dummy window. It disables physical controller drivers, so the runtime can log that it could not enable the PS3 driver. The final line should read `0 failed`. Checks include concurrent reads, stick travel, pressure, hot-plugging, separate ports, a flight stick enumerated before the gamepad and both rumble motors.

Of 200 simulated 1–12 ms taps, the original input path detected 76 at 60 FPS and 136 at 120 FPS. The updated path detected all 200 at each rate. The simulation varies event timing relative to game reads. These counts do not measure device latency.

In muted Windows gameplay, a virtual press and release in the same SDL event batch triggered one jump and landing at each frame rate. With a flight stick listed first, the gamepad also triggered a jump and received vibration. For the same 0.8-second test effect, the binary motor's pulse interval at 120 FPS changed from about 33 ms to 67 ms, matching 60 FPS. The analog motor level stayed at 127 out of 255. The check measured commands received by SDL's virtual gamepad. Physical response and vibration strength still need a hands-on check.

The matched runs used a test checkpoint that requested three known effects on button presses. Both frame rates produced 12 pulses, 6 pulses and one continuous burst, then sent a stop to both motors. Runs with frame gaps or an overlapping hit effect were excluded from the timing comparison. Only the pad object changed in the normal game and engine archives.

### Cutscenes, dialogue and music fades

Jak 1 used to advance a music fade by a fixed amount per frame. At 120 FPS that cut its duration in half. The [sound handler](../game/overlord/jak1/srpc.cpp) now scales each step above 60 FPS and carries the fractional part into the next frame. Both editions share this code. Rates at or below 60 FPS keep their original steps. Disabling either fade still makes that direction finish immediately.

Run the [music fade test](../test/rejak/test_music_fade.cpp) from the project root in an x64 developer shell. It calls the game's sound handler without starting the game or playing audio.

```powershell
cmake --build out/build/Release --target rejak-music-fade-test --parallel 4
& .\out\build\Release\bin\rejak-music-fade-test.exe
```

The original handler failed 38 of 81 checks. The corrected handler passed all 81, including fade-outs, reversals, restarts and rate changes. At a steady 60 FPS or higher, fade-in takes about 1.07 seconds and fade-out takes about 2.13 seconds. Missed frames can still extend them.

| Faithful opening scene | Before | After |
| --- | ---: | ---: |
| 60 FPS fade-in | 64 steps in 1,084 ms | 64 steps in 1,078 ms |
| 120 FPS fade-in | 64 steps in 551 ms | 128 steps in 1,089 ms |

These times measure the fade control from zero to full. The opening scene also turns down the music separately.

The Windows tests started at `intro-start` with isolated profiles, English dialogue and subtitles, 2560 × 1440, VSync off and MSAA off. The game mixed the real 48 kHz stream before silencing output. At both 60 and 120 FPS, all 22 parts of the first scene played through into the second. Across roughly 86 seconds the stream and mixer elapsed times differed by 1.1 ms at 60 FPS and 0.6 ms at 120 FPS.

All 20 lines and nine clears landed on the same [authored subtitle frames](../game/assets/jak1/subtitle/subtitle_meta_en-US.json). The corresponding dialogue positions differed by at most 11.72 ms. The test read each cue two updates after its source timestamp. That later reading came 20–40 ms sooner at 120 FPS. No dialogue, animation or subtitle offsets changed.

Separate runs toggled subtitles off and on with Square, then skipped with Triangle. Both returned to play and cleared the text. The full 60 FPS run preceded a correction for restarting a fade-out after a forced stop. A short run on the final build rechecked the 60 FPS opening fade and first cue.

Both rates logged missing animation slots while levels loaded, before the affected actors were due to appear. These checks covered the timing of the first scene and the transition into the second. Visible lip sync, speaker latency and the rest of the campaign remain unverified.

### Windows frame pacing

The renderer queries the MSAA limit once per OpenGL context. The Windows frame limiter releases its 1 ms timer request only when the request succeeded. The wait algorithm is unchanged. In a local interleaved trial, a higher-resolution wait reduced busy waiting but missed the deadline by more than 0.5 ms on 10 of 1,400 waits versus 7 of 1,397 with the existing method.

Set `REJAK_DISPLAY_TIMING=1` before launch to diagnose a hitch. Slow-frame reports cover the time between swap returns. They separate preparation, waiting for game data, rendering, overlay, limiting and presentation. Submission overrun is the excess time between consecutive limiter releases. It includes earlier work, so do not add it to the phase durations or treat it as sleep time. Reports skip frames without game data and are capped at eight per second. Leave the variable unset for normal play.

On Windows, the same switch enables [SDL display diagnostics](../third-party/SDL/src/video/windows/SDL_windowsmodes.c). Capture standard error as well as the game log. SDL reports calls taking at least 8 ms during a display refresh, including DXGI output lookup, current display settings, refresh rate, GDI pixel format and HDR queries. The overall Windows refresh includes these steps. A slow fullscreen mode scan is reported separately.

The [Windows message trace](../third-party/SDL/src/video/windows/SDL_windowsevents.c) uses the same threshold and clock. For a slow `SDL_PollEvent`, compare start times with `WIN_PumpEvents`, `PeekMessage`, `DispatchMessage` and `WIN_WindowProc`. These spans can nest, so do not sum them. Windows can deliver a sent message inside `PeekMessage` even if it returns an empty queue. The returned message ID alone cannot identify what caused the delay. Look for a nested `WIN_WindowProc` entry. Message `0x007E` is a display change.

Two 20-second stationary Sandover samples at 2560x1440, 120 FPS cap, VSync off and no MSAA used muted instrumented Windows builds on a Ryzen 7 7700X and RTX 5070 Ti. The [baseline](../out/faithful-pacing/qa/runs/baseline/report.md) averaged 117.93 swaps/s with 32 intervals over 12.5 ms. The [follow-up](../out/faithful-pacing/qa/runs/final/report.md) averaged 119.48 with 12 such intervals. The worst baseline interval included 21.93 ms of rendering and 31.18 ms in presentation. Background load varied. Neither sample establishes a sustained performance gain or a fix for the intermittent stalls.

### Windows resolution scans

Windows can list several modes that ask DXGI for the same refresh rate, even when other modes appear between them. During a fullscreen scan, ReJak keeps up to 32 successful matches for one output, keyed by width, height and nominal frequency. It replaces the oldest entry first and discards the cache when the scan ends. Failed matches and results with a zero denominator are never cached. Each mode still goes through the normal format and compatibility checks.

To compare builds, save the original SDL3 DLL as `out/display-trace/original.dll` before rebuilding, or substitute the path to an existing copy. From the repository root, run the [Windows check](../test/rejak/check_display_modes.py) with the two local DLLs. Use trusted builds of the same architecture as Python. The check runs each scan in a new process, reads the active displays and compares the ordered mode lists, including pixel formats and exact refresh fractions. Keep the display configuration stable during the test.

```powershell
python -B test/rejak/check_display_modes.py out/display-trace/original.dll out/build/Release/bin/SDL3.dll
```

An earlier two-display test measured the benefit of keeping just the last match. Median scans fell from 5.3 to 3.6 ms for 30 modes and from 93.6 to 44.8 ms for 126 modes.

The four-display test below compares that single-entry version with the 32-entry cache on Windows with an RTX 5070 Ti. Times are medians per build, with 10 fresh processes and 12 repeat scans in hidden windows per display. A separate instrumented build counted DXGI calls. All 513 modes matched in order, including their exact refresh fractions. Simulated removal and reconnection of the three secondary displays delivered identical SDL events. No physical connections or monitor settings changed.

| Display | Modes | DXGI calls, before → after | Fresh process (ms) | Repeat scan (ms) |
| --- | ---: | ---: | ---: | ---: |
| XG27AQDMG | 288 | 520 → 288 | 394.68 → 217.82 | 323.27 → 195.86 |
| Gateway EV700B | 30 | 31 → 30 | 4.17 → 4.28 | 3.86 → 3.53 |
| NS43DF710NA21 | 63 | 75 → 66 | 8.79 → 8.16 | 8.54 → 7.65 |
| LG ULTRAGEAR | 132 | 148 → 136 | 44.36 → 47.02 | 42.83 → 42.60 |

Most of the saving came from the primary display. The Gateway and LG results varied by test. In three muted Faithful launches per build at 120 FPS, the median fullscreen scan fell from 305 to 211 ms. All four updated runs (three at 120 FPS and one at 60 FPS) reached the center Power Cell at tick 1915 using scripted input and an isolated Lost Precursor City checkpoint.

### Desktop display changes during play

An earlier baseline run missed the pickup during a 1,715 ms `SDL_PollEvent`. The Windows display refresh started 844 ms into the poll and took 871 ms, including 843 ms in four current refresh-rate lookups. No fullscreen scan ran during the stall.

ReJak now checks each desktop output against its previous Windows target and video signal. If both are unchanged and the desktop mode matches, it keeps the last successful DXGI fraction. This matters on the TV, where Windows reports 59940/1000 and DXGI reports 60000/1001. New outputs, changed timings, ambiguous cloned displays and missing data take the normal DXGI path. Failed lookups cannot supply a reusable result. SDL still checks display presence, bounds, orientation and HDR.

Add `--refreshes 10` to the comparison command to send ten synthetic display changes to a hidden test window per sample. The check verifies the desktop modes after each notification and compares the full lists across builds. On the four-display setup above, 60 notifications per build reduced median handling time from 2.48 to 1.16 ms. Two simulated disconnect and reconnect cycles reproduced the same SDL events. Only the three returning outputs required fresh matches.

Three scripted 120 FPS Faithful runs per build sent four notifications each to the game window during the same Lost Precursor City jump sequence. The median of the longest gaps between input samples fell from 24.56 to 9.18 ms. All three updated runs recorded 920 of 920 samples, up from 918 each. The 60 FPS check recorded all 460 samples. All reached the Power Cell at tick 1915.

The original 1,715 ms stall did not recur. The first 844 ms remain unexplained. A separate startup trace caught 517 ms inside `PeekMessage` without a slow SDL window procedure. Initial DXGI queries can also still block. These tests did not physically disconnect displays or measure sustained frame rate.

### Frame handoff at 120 FPS

The OpenGL renderer now keeps a frame that arrives just after its 40 ms wait expires. Previously it could mark that frame complete without drawing it. The game and renderer now check and update the pending frame under one lock. When the graphics loop ends, it releases both frame and vsync waiters before the runtime joins the game thread.

A local CPU test injected a normal frame and a movie frame immediately after the timeout, and forced a notification between checking the pending flag and sleeping. The previous code failed six of eleven checks. The final version passed all 21 checks, including shutdown cases and a stress run with 150 submissions. The test used the actual handoff code with a stubbed draw call. An isolated Windows game run also exited cleanly on an SDL quit event at the title screen.

In Sandover Village, two muted runs rotated the camera for 24.5 seconds each at 2560×1440, 120 FPS, VSync off and no MSAA. The test used 360-frame blocks of normal and above-normal render thread priority in an ABBA sequence, reversing the order on the second run. At normal priority, the original handoff averaged 119.79 swaps/s with two intervals over 12.5 ms. The corrected handoff averaged 119.99 with none. Each comparison used 1,428 intervals from complete blocks, excluding the first three frames per block. These CPU-side swap timings cannot establish a sustained improvement or how often the race occurs during play. Raising thread priority and flushing graphics commands early showed no consistent benefit. Neither experiment is enabled in the game.

### Streaming level textures at 120 FPS

Both editions now reserve space for the full set of mipmaps when loading Jak 1 level textures on OpenGL 4.2 or newer. This reduces the time the render thread spends generating smaller texture sizes for distant scenery. Shared textures, other games and drivers without texture storage keep the original upload path. No settings change is needed.

To check this in Sandover Village, load a save near the Green Sage's hut and start moving or jumping while Sentinel Beach loads in the background. With `REJAK_DISPLAY_TIMING=1`, check for `stage texture took` messages between `loaded beach-vis` and `PC unloading title`. The loader prints only stages over 5 ms. Use the slow-frame breakdown to check for delays elsewhere.

Four instrumented Windows runs used the same isolated save, scripted inputs, 2560×1440, a 120 FPS cap, VSync off and no MSAA on an RTX 5070 Ti with driver 621.01. Each run uploaded all 670 beach textures. The totals below sum time spent inside the texture stage on the render thread across multiple frames. They include driver waits and exclude the other loading stages.

| Beach texture uploads | Original, run 1 | Original, run 2 | Updated, run 1 | Updated, run 2 |
| --- | ---: | ---: | ---: | ---: |
| Total time in texture stage | 97.0 ms | 268.6 ms | 13.7 ms | 10.9 ms |
| Longest texture batch | 4.75 ms | 5.91 ms | 2.16 ms | 0.69 ms |
| Time from level request to ready | 759 ms | 992 ms | 758 ms | 758 ms |

The earlier severe hitch did not recur during beach uploads in either baseline run, so these results establish lower upload cost only. Two frames in the second updated run took 16–18 ms well after the level was ready, mainly in the limiter and buffer swap. A fifth run with the Release loader and no texture probe averaged 119.99 swaps per second during 12 seconds of scripted play.

After the gameplay runs, a final guard kept textures without pixel data on the original allocation path. On the rebuilt version, an OpenGL readback compared all 670 beach textures and their 3,478 generated mip levels. All pixels matched on this driver. A CPU test with simulated OpenGL calls checked the upload path and mip count across 10,430 textures in 26 Jak 1 files. All had pixel data. Other GPUs and operating systems remain untested.

### Level unloading and frame pacing

The [loader](../game/graphics/opengl_renderer/loader/Loader.cpp) now releases shrub and terrain buffers once each. It disconnects textures and models on the render thread, then sends the old level to the file loader for CPU cleanup. One level can wait for cleanup while the worker is busy, so memory use can rise briefly. OpenGL deletes still run on the render thread, up to five buffers or twenty textures per update.

To run the [regression test](../test/test_level_unload.cpp) from the project root after building Release and extracting Jak 1, use the same developer shell as the game build. The test uses a hidden OpenGL window and reads the extracted levels directly. It needs no save.

```powershell
cmake --build out/build/Release --target test_level_unload --parallel 4
.\out\build\Release\bin\test_level_unload.exe
```

Expect `Passed 8 level unloads and 4 common reloads.` On Windows with an RTX 5070 Ti and driver 621.01, the original loader left 15 buffers holding 37.9 MiB of allocated storage and issued eight duplicate deletes. The updated loader released all 234 buffers and 4,143 textures without duplicate buffer deletes. These counts measure OpenGL objects and their requested storage. The driver decides when to reclaim physical memory. Four uses of **Force Reload Common** also kept just the two current model buffers, down from ten.

On the seven gameplay levels, freeing CPU data alone previously took 2.90–7.28 ms on the render thread. The final build spent at most 0.056 ms in any unload update on this route. A separate comparison timed how long a waiting thread took to resume after the new level was ready. Releasing the lock before freeing temporary file data reduced that median from 2.98 ms to 0.011 ms over 28 loads per version. Neither measurement includes the time to draw a frame.

Two muted 24-second Sandover sequences using the final loader repeated jumps and attacks while Sentinel Beach streamed in. Both used the same isolated save, 2560×1440, a 120 FPS cap, VSync off and no MSAA. Across 5,758 complete intervals, the game averaged 119.97 swaps per second. The two intervals above 12.5 ms lasted 12.63 and 14.57 ms. The limiter released on time in both, but presentation took 4.52 and 6.46 ms. Three separate late wakeups produced 9.81–10.55 ms frames. The limiter is unchanged. These short runs measure swap timing on this PC and cannot establish sustained performance.

### Camera clearance and slow movement

Two isolated Sandover runs used scripted input at 60 and 120 FPS with Modern camera controls, a 30% deadzone and Smooth movement off. In each direction, 25% stick input stayed still and 35% and 65% produced walking input at both rates. After matching each raw input to the next pad read, all 1,533 paired samples matched the expected magnitude within the log's rounding precision.

Near the village wall, hold the right stick in each direction, then walk away from the wall. The wall should limit rotation. The camera should pull in to keep Jak visible, then widen as he walks away. The three distance settings reached their usual horizontal follow distances at the following times from the start of the retreat.

| Distance | 60 FPS | 120 FPS |
| --- | ---: | ---: |
| Original (10 m) | 0.450 s | 0.458 s |
| Far (11.5 m) | 0.600 s | 0.608 s |
| Farther (13 m) | 0.750 s | 0.758 s |

The wall prevented complete turns during the 4.2-second sweeps. Starting angles differed between settings. Farther reached its usual 13 m follow distance but the wall still limited its maximum extension to about 15.5 m at the end of the route. The static mesh check found no line-of-sight obstruction over 10 cm between the camera and a point 2.15 m above Jak on this route. This check excludes moving objects and does not test other levels.

For the zero-deadzone regression, hold each pair of center bytes (127 or 128 on each axis) at rest before walking. Previously three pairs entered the walk state at 120 FPS. After the fix all four stayed stationary, while adjacent inputs (126, 127) and (128, 129) still registered movement.

### Jump height and punch distance at 120 FPS

Both editions share Jak 1's movement code. At high frame rates the game now applies the full jump animation offset during collision checks and scales the gravity correction to half a physics step. Punches keep the original 1/60 s windup and slow down according to the length of each step after release. These changes require no new settings.

Five muted Windows runs used isolated copies of a Sandover Village save at 2560×1440 with VSync and MSAA off. The table uses scripted inputs during steady play. Heights are relative to the starting position. Punch distances include the glide after release.

| Action | 60 FPS reference | 120 FPS before | 120 FPS corrected |
| --- | ---: | ---: | ---: |
| Standing jump | 3.482 m | 3.199 m | 3.484 m |
| Double jump | 5.836 m | 5.239 m | 5.769 m |
| First punch (285°) | 4.886 m | 4.114 m | 4.932 m |
| Return punch (105°) | 4.541 m | 3.919 m | 4.580 m |

To repeat the comparison, start at rest near the Green Sage's hut. Hold Jump for 300 ms. For a double jump, press again 400 ms after the first press and hold for 250 ms. For a landing check, press again at 650 ms instead. At both rates Jak was grounded on that input and jumped on the following update.

Tap Spin and Punch separately for 100 ms each. Before each punch, move at full stick for 200 ms in the indicated direction, then rest for 600 ms. Headings are measured from +Z toward +X. Spin lasted about 383 ms and Punch lasted 350 ms at both rates. In the first punch, travel after release was 2.184 m at 60 FPS and improved from 1.128 to 2.201 m at 120 FPS. The return punch starts on a slightly different slope.

For the roll-jump, run for 400 ms, hold L1 for 100 ms, then press Jump 200 ms after releasing L1. The flip itself travelled 18.10 m at 60 FPS and 17.84 m at 120 FPS on this route before the [downhill roll-jump fix](#crossing-gaps-on-sentinel-beach).

The last punch revision was replayed at 120 FPS only. The 60 FPS run used the preceding revision, which has the same 60 FPS windup and release multiplier. A 500 ms punch hold completed at 120 FPS. These tests cover movement and attack states in open space. See [enemy combat](#enemy-combat-at-60-and-120-fps) for the follow-up hit tests.

### Held jumps during a stall

During texture loading, the game clock sometimes skipped the 100 ms point where a held jump reaches full strength. Two jumps in Sandover peaked at just 3.233 m and 3.084 m. [The jump code](../goal_src/jak1/engine/target/target.gc) now applies the missed adjustment once if Jump was held on both sides of the slow frame. This works at both 60 and 120 FPS for ordinary jumps and double jumps while rising, below the requested height and clear of ceilings. A release or fresh press detected on the first update after the stall gets no extra lift. The change does not shorten loading stalls.

Two additional muted 120 FPS runs used the same isolated save and scripted inputs. The test build paused the graphics thread immediately after presenting a frame seven times per run. To reproduce the largest height loss, hold Jump for 300 ms and delay the update at tick 20 so the next update lands at tick 35. This skips tick 30 on the 300 Hz game clock. For the double jump, skip from tick 25 to 35 of the second press. Compare each jump with its uninterrupted control in the same run.

| Jump | Before | After | Uninterrupted after |
| --- | ---: | ---: | ---: |
| Four held jumps with stalls | 2.690–3.325 m | 3.483–3.486 m | 3.483 m |
| Double jump with a stall | 5.580 m | 5.803 m | 5.774 m |
| 50 ms tap, stall after release | 2.124 m | 2.047 m | 2.047 m |

The 50 ms tap matched its uninterrupted control in both runs. The last held sample fell on tick 13 in the first run and tick 12 in the second because the clock alternates between two and three ticks per update. A release first observed after the stall also stayed below full height. The stalled double jump peaked 2.9 cm above its control. These checks used scripted input on open ground. The 60 FPS stall cases were modeled only. Ceiling contact and physical controller timing remain untested in play.

### Enemy combat at 60 and 120 FPS

On Sentinel Beach, the [Lurker Worm](../goal_src/jak1/levels/beach/lurkerworm.gc) used to check whether to strike and count down its rest on every frame. At 120 FPS it got twice as many chances to bite per second. It now checks immediately and then once per five ticks of the 300 Hz game clock. Animation and particles still update every frame.

[Hit reactions](../goal_src/jak1/engine/target/target-death.gc) now use the same half-step gravity correction as jumping. The original 60 FPS correction added too much upward speed at higher frame rates. Both editions share this code. Damage values and invulnerability timers are unchanged.

The comparison used isolated profiles and a test checkpoint on Sentinel Beach at 2560×1440 with VSync and MSAA off. For the worm test, stand still 4 m along +Z from actor 3253, facing it. Measure rise from the last sample before `target-hit` to the peak. For repeatable attack timing, the test build set each rest to 21 checks and made the proximity roll succeed only on check 11 of the second rest. The other three rests expired normally, including the last one before the worm sank.

| Controlled encounter | 60 FPS before and after | 120 FPS before | 120 FPS after |
| --- | ---: | ---: | ---: |
| First rest | 333 ms | 167 ms | 333 ms |
| Second rest | 167 ms | 83 ms | 167 ms |
| Time between damaging hits | 3.550 s | 3.140 s | 3.557 s |
| Rise on first hit | 1.221 m | 1.268 m | 1.219 m |
| Rise on second hit | 1.213 m | 1.257 m | 1.207 m |

Repeating with the normal random rolls gave the same heights to the nearest millimeter. Attack times varied as expected. Each damaging hit took one health point. No test checkpoint or fixed roll is part of the player build.

For the crab test, face actor 2931 from 4.5 m along +Z. From the first grounded stance, tap Punch for 100 ms at 250 ms, then Spin for 100 ms at 2.067 s. Before the fixes, the punch pushed the closed crab 9.50 m at 60 FPS and 9.62 m at 120 FPS. At both rates the spin defeated the crab as it opened its shell. Jak kept all three health points.

Omit Spin to let the crab counterattack. Jak lost one health point at both rates. His rise was 1.317 m at 60 FPS and changed from 1.454 m to 1.402 m at 120 FPS. A follow-up replay at both rates reproduced those heights. Jak started the hit 1.610 m from the crab at 60 FPS and 1.650 m away at 120 FPS. Its solid body deflected him on the first update at 60 FPS and the second at 120 FPS. An airborne hit without that contact reached 1.499 m and 1.500 m respectively. The launch speed and collision response were left unchanged in the follow-up.

### High jumps during a crab push

At 120 FPS the crab's shell can lift Jak a few millimeters, briefly breaking ground contact. Pressing Crouch and Jump together during that gap used to start an ordinary jump. [The crouch check](../goal_src/jak1/engine/target/target-util.gc) now allows up to five game ticks (1/60 s) since surface contact when Jak is standing still, an actor is pushing him sideways and he has no upward velocity. This applies above 60 FPS. Jak must have had solid footing more recently than his last partial contact with an edge. The check leaves ground flags, rolls and damage rules alone.

To repeat the check, use the crab and punch timing above. Count ticks from the first grounded stance at 300 ticks per second. Leave the stick centered and hold L1 and Cross together for 300 ms. Try ticks 670, 680 and 685 in separate runs. At 120 FPS all three attempts changed from a regular jump to the high-jump windup on the next update. The crab can still interrupt that windup. At tick 685, L1 alone began a crouch on the next update instead of the third.

All three inputs still started high jumps after the ledge fix. The clean tick 685 rerun with the standard SDL library matched all 416 samples of position, state, animation, health and buttons from before the ledge fix. Check each scheduled press and release against the pad samples. A script can reach its end time and exit successfully even when a stall skips an input.

The 60 FPS comparison at tick 685 matched all 208 samples before and after the initial change for Jak's position, state and health. A regular jump at tick 685 and a late sideways roll at 120 FPS also matched their original runs. For that roll, hold the stick fully toward +X starting at tick 675 and tap L1 for 100 ms at tick 685. The crab hit Jak at both rates.

For an earlier dodge, hold the stick toward +X from tick 565 to 765 and tap L1 for 100 ms at tick 625. At 45%, 70% and full stick, Jak rolled clear at both rates. Keep watching after he stops. At full stick he still had three health points when the original test ended at tick 950, but the crab caught him at tick 1000 at 60 FPS and tick 995 at 120 FPS.

### Jumping at a ledge

The ledge test used the real Sentinel Beach terrain with a test-only checkpoint at (-347.655, 23.900, -440.549) m. Walking toward −Z from tick 60 to 245 produced a fall, slide and landing at both rates. For a controlled push, the test moved crab 2937 to (-347.655, 23.586, -437.549) m and scripted its movement toward −Z at 5 m/s. The crab normally lives elsewhere. The player build contains neither the test checkpoint nor the scripted path.

With the stick centered, hold L1 and Cross for 300 ms starting at tick 370. At that point Jak had lost surface contact and the game had recorded partial footing at the lip. Before the edge check, he started an ordinary jump at 60 FPS and a high jump at 120 FPS. Afterward he started an ordinary jump at both rates. Measured from the input sample, his rise was 3.483 m at 60 FPS and changed from 5.489 m to 3.484 m at 120 FPS. All 135 samples of position, state and health matched the original 60 FPS run. Pressing earlier at tick 345 still started a high jump on the plateau at 120 FPS.

These automated on-foot checks covered one ledge and two frame rates. A seam can also register partial footing, and a fast push might skip the edge entirely. Partial footing with a physical controller, while riding Flut Flut or in the tubes in the Lost Precursor City remains untested.

### Crossing gaps on Sentinel Beach

Jak used to lose 10% of his horizontal speed every update after a roll-jump flip. That cost him enough distance at 120 FPS to miss a platform roughly 11.7 m below takeoff. The [glide](../goal_src/jak1/engine/target/target.gc) keeps the first braking step and scales subsequent braking to the selected frame rate above 60 FPS. Both editions share the change. The flip animation, attack timing and double jump are unchanged.

| Downhill roll-jump | Horizontal travel from first flip sample to touchdown | Landing |
| --- | ---: | --- |
| 60 FPS before and after | 20.451 m | Grass at tick 605 |
| 120 FPS before | 19.064 m | Sand about 2.6 m lower at tick 625 |
| 120 FPS after | 20.515 m | Grass at tick 605 |

To repeat the test, use a test-only checkpoint at (−87.776, 15.960, −332.134) m facing −Z. Count from the first grounded stance at 300 ticks per second. Hold the stick fully toward 175° from tick 60 to 510, L1 from 180 to 210 and Jump from 270 to 315. Both original 120 FPS runs missed. All three corrected runs reached the grass. Pressing Jump again at tick 620 for 90 ticks produced a regular jump at both rates. All 156 position samples in the original 60 FPS comparison matched the corrected run.

Two other crossings used the same terrain and isolated profiles at 2560×1440 with VSync and MSAA off. Inputs were scripted and audio was muted.

* **Double jump.** From (−35.280, 35.510, −367.914) m, run toward 190° from tick 60. Jump at tick 180 or 220, hold for 90 ticks, release for 30 and hold again for 75. Keep running until 360 ticks after the first press. Both rates recovered from partial footing on the earlier jump and landed directly on solid ground on the later jump.
* **Uphill roll-jump.** From (−271.180, 17.630, −490.340) m, use the downhill button timing toward 105°, center the stick at tick 500 and jump at 515. Both rates landed and chained into a high jump. Starting farther back at (−272.390, 17.650, −490.020) m, centering at 490 and jumping at 505 clipped the lip before the glide. Both 120 FPS runs accepted the high jump. At 60 FPS one run ended on the edge and another grabbed it after a regular jump. Their approaches already differed by about 2.6 cm at takeoff. This edge case remains open.

### Grabbing and climbing a ledge

At 120 FPS Jak used to pull toward a ledge twice as fast and climb 9 cm farther than at 60 FPS. The [pull](../goal_src/jak1/engine/target/logic-target.gc) now follows elapsed game time, up to the original 30 cm per update. The [climb](../goal_src/jak1/engine/target/target2.gc) stops moving Jak at the same point in the animation as at 60 FPS. The 200 ms wait before jumping up and the input buffer are unchanged.

| Sentinel Beach measurement | 60 FPS | 120 FPS before | 120 FPS corrected |
| --- | ---: | ---: | ---: |
| Speed during the pull | 18 m/s | 36 m/s | 18 m/s |
| Rise during the climb animation | 3.420 m | 3.510 m | 3.420 m |
| Peak elevation after the earliest climb | 37.098 m | 37.400 m | 37.135 m |
| Peak elevation after waiting on the ledge | 37.422 m | 37.578 m | 37.481 m |

To repeat the test, use the double-jump checkpoint above. Run toward 190° from tick 60 to 525. Hold Jump from 150 to 240 and again from 270 to 345. This short approach leaves Jak hanging from the far ledge. With the stick centered, hold Jump for 90 ticks on each press.

* **Early climb.** Press at tick 550 and again at 830. Both rates started climbing 60 ticks after the first grab sample and jumped again after landing.
* **Delayed climb.** Press at 720 and again at 970. Both corrected runs had solid footing at tick 970 and jumped on the next update. Across these two routes, all 496 recorded positions, velocities and movement states at 60 FPS matched the original runs.
* **Drop.** Press from 530 to 560. This was too early to climb at either rate. Hold the stick away at 10° from 660 to 805 and press Jump from 720 to 750. Both rates let go and landed below.

On that drop, brushing the wall before grabbing the ledge changed how far Jak traveled after letting go. With the first jump at tick 150, only the 60 FPS run touched the wall. Starting at tick 145 at 60 FPS avoided it, while tick 155 at 120 FPS produced contact. Travel from push-off to landing was 4.74–4.77 m with contact and 1.41–1.48 m without it. The friction rules are unchanged.

The checks used scripted inputs and isolated saves. Of 19 muted sessions, 14 passed the input and timing checks. One checkpoint timed out and four runs had timing gaps. The final build repeated the early climb at 120 FPS after a change to account for slow frames. The other corrected runs used the same movement calculations at steady rates. Slow frames were modeled separately. Moving ledges and physical controller feel remain untested.

### Flut Flut jumps on Snowy Mountain

If a slow frame skipped the 100 ms mark, Flut Flut could lose 63 cm of height even with Cross held. [Single and double jumps](../goal_src/jak1/levels/flut_common/target-flut.gc) now use the [same safeguard as Jak on foot](#held-jumps-during-a-stall). Both editions share the code. These checks used Faithful.

Mount Flut Flut and move off the pad onto level snow near (600.4, 249.4, −3413.4) m. Center the stick and hold Cross for 90 ticks of the 300 Hz game clock. For a double jump, press again at tick 120 and hold for 75 ticks. In the test build, pause the graphics thread immediately after presenting the indicated frame so the next input sample skips tick 30 of that press. Measure peak height above takeoff.

| Jump and skipped interval | 60 FPS before | 60 FPS after | 120 FPS before | 120 FPS after |
| --- | ---: | ---: | ---: | ---: |
| Single, ticks 20 to 35 | 5.665 m | 6.300 m | 5.667 m | 6.300 m |
| Single, ticks 25 to 40 | 5.983 m | 6.300 m | 5.983 m | 6.300 m |
| Double, ticks 20 to 35 of second press | 7.156 m | 7.456 m | 7.159 m | 7.461 m |

Each corrected jump peaked within 1 mm of its uninterrupted control in the same run. A 50 ms tap followed by a stall matched its own control. At 120 FPS the last held sample can fall on tick 12 or 13, so tap height varied between runs. Releasing Cross during the delay kept the jump below full height at both rates.

For a separate run across the first two timed platforms, start counting 100 ticks after entering the mounted stance on the pad. Use full stick at 317° from tick 0 to 320 to press the switch, 210° from 540 to 1125 and 212° from 1340 to 1850. Center the stick between those intervals. Start the double jumps at ticks 720 and 1405 with the button timing above. Headings run from +Z toward +X.

Both rates reached the initial 10 m/s descent limit and landed at ticks 1105 and 1830. Horizontal travel was 25.27 and 27.12 m at 60 FPS, and 25.28 and 27.09 m at 120 FPS.

Both rates also cleared both gaps with delays at ticks 740 and 1545. At 120 FPS the first crossing shortened to 24.78 m. The [game clock](../goal_src/jak1/engine/draw/drawable.gc) advanced six intervals during the delay, while [physics](../goal_src/jak1/engine/gfx/hw/display.gc) advanced at most four. The second press came after 400 ms on the clock but only 383 ms of movement. The physics limit is unchanged.

Eight of 13 scripted Windows sessions supplied these measurements at 2560×1440 with isolated profiles and muted audio. All eight passed the timing checks outside the planned pauses. One setup run landed back on the mounting pad and four sessions had extra timing gaps. In one of those, a 764 ms gap at 120 FPS interrupted the approach and Flut Flut missed the switch. Physical controller feel on these jumps remains untested.

### Flut Flut attacks in Boggy Swamp

The [attack animations](../goal_src/jak1/levels/flut_common/target-flut.gc) carry Flut Flut forward at the previous speed on their first frame. At 120 FPS that frame lasted half as long as at 60 FPS. The running attack, aerial attack and landing now keep that speed for two updates at a steady 120 FPS. An extra update must fit inside the original 1/60 second, even when a frame runs late. Both editions share the change. These checks used Faithful.

| Horizontal travel from pressing Square | 60 FPS | 120 FPS before | 120 FPS corrected |
| --- | ---: | ---: | ---: |
| Running attack to rest | 19.523 m | 19.357 m | 19.521 m |
| Single jump attack to touchdown | 7.765 m | 7.597 m | 7.765 m |
| Single jump attack to rest | 12.507 m | 12.129 m | 12.512 m |
| Double jump attack to touchdown | 8.628 m | 8.244 m | 8.413 m |
| Double jump attack to rest | 13.116 m | 12.775 m | 13.115 m |

Use a test checkpoint at (559.26, 0.85, −2127.55) m facing −Z with the mount unlocked. Start each route 100 ticks after entering the mounted stance. Count 300 ticks per second and measure headings from +Z toward +X. Use full stick for each run and center it between runs.

* **Running attack and glide.** Run toward 165° from tick 0 to 215. Release the stick and hold Square from 215 to 245. Each attack hit the crate once. At 120 FPS the contact moved from tick 403 to tick 395, matching the 60 FPS run. Run toward 345° from 710 to 1190. Hold Cross from 785 to 875 and again from 905 to 980. Both rates reached the 10 m/s descent limit, landed on the raised pad at tick 1145 and dismounted.
* **Aerial attacks.** Run toward 202° from tick 0 to 160, then release the stick. Hold Cross from 330 to 420 and Square from 460 to 490. Hold Cross from 975 to 1065 and again from 1095 to 1170, then Square from 1185 to 1215. With the fix, the first attack touched down 150 ticks after Square at both rates. On the higher attack, the first grounded sample at 120 FPS came 3 ticks earlier and 22 cm short of the 60 FPS sample. At 160 ticks after Square, both had traveled 8.628 m and landed on the same surface.

Of 15 muted Windows sessions at 2560×1440 with isolated profiles, eight passed every timing check, including both final 120 FPS replays. Seven had gaps. The original 120 FPS crate run had one gap after dismounting, outside the measurements. The table uses uninterrupted intervals and the original 60 FPS baseline. The earlier 60 FPS replays had timing gaps, so the final two runs focused on 120 FPS. Slow frames and other rates were checked in a timing model. Enemy hits and physical controller feel remain untested on these routes.

### Swimming, diving and water exits

At 120 FPS, diving with the stick centered carried Jak about half a meter farther forward. He also rose too fast in deep pools. [Dive entry](../goal_src/jak1/engine/target/logic-target.gc) now applies the original amount of drag when the animation sets horizontal velocity. [Resurfacing](../goal_src/jak1/engine/target/target2.gc) accounts for gravity between movement updates. Both editions share these changes. The checks used Faithful.

| Spider Cave measurement | 60 FPS | 120 FPS before | 120 FPS corrected |
| --- | ---: | ---: | ---: |
| Forward travel during dive entry, stick centered | 0.979 m | 1.482 m | 0.979 m |
| Steady rise after turning underwater | 3.0 m/s | 3.5 m/s | 3.0 m/s |
| Peak rise speed with Cross | 5.0 m/s | 5.5 m/s | 5.0 m/s |

To repeat, start in the main cave pool near (935.76, 36.35, −3034.5) m facing −Z. Start counting 100 ticks after entering the swimming stance, at 300 ticks per second. Center the stick, hold Square from tick 90 to 1240, then press Cross from 1980 to 2030. Measure horizontal travel until the dive animation switches to the downward stroke. Measure steady rise from 1800 to 1980, after the turn. Sentinel Beach caps dives at 8 m below sea level, so Jak can surface there before reaching the steady stroke.

The table uses uninterrupted intervals from scripted Windows runs at 2560 × 1440 with isolated profiles. All 538 samples in the 60 FPS replay matched the original movement states and velocities. Positions differed by less than 0.1 mm. The corrected 120 FPS replay missed two updates during the turn, outside the measured intervals. The final revision also avoids applying drag twice when a frame includes two physics steps. In a separate run with stalls, the dive traveled 0.953 m. Unboosted rise averaged 3.0 m/s on frames with one to three steps and 2.75 m/s on frames with four.

On Sentinel Beach, start near (−145, 1, −388) m with the same clock setup. Swim toward −Z from tick 90 to 1100. Hold Square from 390 to 885 and Cross from 1005 to 1100. Center the stick until 1440, swim toward +X until 1800, then head toward +Z. Hold Cross from 1995 to 2070 to jump toward shore.

After the dive and rise fixes, both rates completed the beach route through reentry, wading and walking onto sand. These runs had timing gaps. On some ocean landings at both rates, the game briefly selected the walking animation for one update before resuming the swim stroke. This remains unchanged.

### Water visibility and shore jumps

At 120 FPS, [the water effects](../goal_src/jak1/engine/common-obs/water.gc) used to produce twice as many bubbles. Bubble, ripple and wake counts now scale with elapsed game time, capped at one 60 Hz update. One-shot splashes keep their original settings. For these checks, start counting 220 ticks after entering the swimming stance.

* **Spider Cave.** From the pool start above, center the stick, hold Square from tick 90 to 1080 and press Cross from 1980 to 2030 and again from 2640 to 2730. Count successful allocations for particle IDs 110 and 111 from tick 700 to 1000. In that second, 120 FPS went from 48 small and 12 large bubbles to 24 and 6, matching 60 FPS.
* **Resurfacing.** At a wave crest, the upward bob could lift Jak out of the pool's collision volume. At 120 FPS he briefly stood and waded in deep water before he could swim again. The game now checks whether he would still be inside the pool without the upward bob. Both rates stayed in the swimming stance until the second Cross press, then cleared the water and returned to swimming. The 120 FPS replay missed one update at tick 1745, outside the particle and resurfacing checks.
* **Sentinel Beach.** Repeat the beach route, press Cross again from tick 3190 to 3280 and center the stick at 3580. The first jump rose 5.05 m at 60 FPS and 5.06 m at 120 FPS. The second rose 5.01 m at both rates and landed directly on sand. The camera reached 90% of its underwater blend at tick 565 and returned below 10% at 1060 at both rates. Camera tuning is unchanged.

Both shore-jump runs passed every input and frame timing check, covering 752 samples at 60 FPS and 1,504 at 120 FPS. Across 13 scripted Faithful sessions with the Original camera distance, isolated saves and muted audio, five passed the full timing checks. Seven had timing gaps. One repeat reached the test time limit and is excluded. The final safeguard for pools that become electrified after entry was compiled and checked offline. The hazard cycle was not playtested.

### Zoomer steering and tipping platforms

At 120 FPS the Zoomer lost turning speed twice as often as at 60 FPS. The [steering calculation](../goal_src/jak1/levels/racer_common/target-racer.gc) now scales both the damping and the target turn rate above 60 FPS. This keeps normal steering and hard slides on the same scale. Both editions use the shared gameplay code. These checks used Faithful.

| Misty Island, first second on the water after landing | 60 FPS | 120 FPS before | 120 FPS corrected |
| --- | ---: | ---: | ---: |
| Right slide, degrees turned | 196.95° | 103.97° | 196.42° |
| Left slide, degrees turned | 197.13° | 104.11° | 196.75° |
| Speed after the right slide | 14.26 m/s | 26.83 m/s | 14.36 m/s |

To repeat, mount the Zoomer near (62.67, 5.16, 1026.81) m. Count from the first riding update at 300 ticks per second. Hold Cross from tick 120 to 1600. Steer fully left from 310 to 540 to clear the dock, then center the stick. At 1000, hold fully right and R1 or fully left and L1 until 1600. Sum the signed heading changes across the angle wrap, starting at first ground contact after the hop. None of these slides touched a wall. All 340 recorded vehicle samples in the 60 FPS right slide matched the original run.

In the Lost Precursor City, [the two platform rings](../goal_src/jak1/levels/sunken/wedge-plats.gc) used to discard part of each turn. In the first five seconds measured, each ring turned 13,500 angle units at 60 FPS and only 13,200 at 120 FPS. Carrying the fractional step restores 13,500 at 120 FPS while retaining the original signed rounding at 60 FPS.

* Start on inner platform 6387 near (777.796, −137.700, −1660.767) m. Allow 100 ticks after spawning before counting. Hold the stick fully right from 1650 to 1925. Press Jump from 1650 to 1735 and again from 1770 to 1860.
* At 60 FPS the platform tipped at tick 1335. At 120 FPS it used to tip about 120 ms later, leaving Jak hanging on the center ledge. With the fix, the platform tipped at 1335 and Jak collected the center Power Cell at 1915 at both rates.
* With movement aimed toward 100° in world space, starting at 1600 produced a ledge grab at both rates. Starting at 1650 or 1680 collected the cell at both rates.

Outer platform 6391 starts just inside the tipping zone and moves out during the first 60 Hz update. Checking halfway through that update used to trigger a full tip at 120 FPS. The platform now moves on each update and waits for the first 60 Hz interval before testing for a tip. A test checkpoint at (783.060, −137.700, −1653.600) m placed Jak directly on it at level startup. With no input he fell and died at 120 FPS before the change. He stayed aboard for the full 1,300 ticks at both rates afterward. Platform 6394 still tipped on startup. This checkpoint isolates the first few seconds of the level, which a player entering from the normal start may never see.

These were scripted inputs in the Windows game with isolated profiles and test checkpoints. A separate run suffered a 584 ms frame, including 542 ms in SDL event polling, and missed the pickup. Long stalls can still change the outcome. The checks measure simulation updates, not physical controller latency or monitor refresh.

### Trophy checks

After changing trophy events, rebuild both the native game and the Jak 1 GOAL archives using the commands above. To run the standalone [persistence checks](../test/rejak/test_rejak_trophies.cpp) from the repository root in a developer shell, use a fresh directory each time.

```powershell
cmake --build out/build/Release --target rejak-trophy-test --parallel 4
& .\out\build\Release\bin\rejak-trophy-test.exe "out/trophy-check-$([guid]::NewGuid())"
```

The 648 native checks cover all 39 IDs, upgrades from earlier profiles, separate editions, restarts, duplicate events, queue ordering, invalid IDs, concurrent unlocks, write failures and Platinum recovery. Warnings during blocked-write tests are expected. A failed write still shows the notification once in that session. The game retries storage when the player earns the same trophy again. If all 38 ordinary markers were saved but the Platinum write was interrupted, the next game launch finishes the unlock.

The expanded launcher was checked with isolated profiles at 1120 × 630 and 800 × 450. The tests compared the displayed illustrations, requirements and locked or earned states across all four pages, exercised keyboard, mouse and simulated XInput navigation, and reopened the list after switching editions.

The Windows mission checks used muted test builds and isolated profiles. The test archives only changed the starting level and test setup in `level` and `level-info`. They left the reward and boss code intact.

* At 60 and 120 FPS, walking the last six meters to the finish rewards in Fire Canyon, Mountain Pass and Lava Tube earned the three Zoom trophies. Waiting at the starting positions at 120 FPS earned nothing. These checks exercised the reward pickups, not the races.
* Spinning into each of the four Citadel generators triggered the corresponding Sage trophy at both rates. Each checkpoint skipped the introductory hints. The normal game automatically collected the released cell. Ending the test after breaking the Red Sage's generator but before collection earned nothing at either rate. For each of the seven rewards, the test checked the notification, illustration, mixed effect and saved marker.

* Scripted Power Cell events exercised all 27 mission trophies, including two different orders for the four Zeppelin cells. Three tethers, a duplicate, unrelated Spider Cave tasks, a missing pickup source and a grant outside play mode did not unlock trophies.
* A checkpoint placed Jak at the actual Snowy Mountain cave pickup. At 60 FPS this awarded **It's Dark in Here**. At 120 FPS a profile seeded with the other 37 ordinary trophies showed **It's Dark in Here** followed by **Top of the Heap** four seconds later. Repeating the pickup after restarting did not show either notification again.
* Advancing the robot to its last phase and sending the white Eco pickup event to the live boss awarded **Battle Hardened** and entered the ending. This checks event handling. It does not verify an uninterrupted campaign or exact PS3 frame timing.

Earlier collectible checks started Jak near the relevant pickup on Geyser Rock with preset totals. Only `level` and `level-info` differed from the normal archive. The tests exercised the real pickups, door and trophy code without replaying the campaign.

* Collecting a fresh Power Cell from starting totals of 24, 49 and 100 unlocked the matching bronze, silver and gold trophies. Starting at 25 and collecting cell 26 did not grant Power Lunch retroactively.
* The silver and gold Orb milestones triggered on the route from the vent to the Blue Eco door. A broken local illustration, silver cup and sound fell back to the bundled files.
* Breaking a crate unlocked the 49th and 112th Scout Fly trophies. In the combined test, the other six flies in the level were already marked as rescued. The seventh fly spawned the last Power Cell. Collecting it showed **Totally Buzzed Out!** followed four seconds later by **Maximum Power!** and saved both unlocks.

Earlier prototype checks covered the original three trophies.

* At 60 FPS, charging at the Geyser Rock vent and running to the door earned **The Orbist** and **Open Sez Me** four seconds apart. Jak stopped before the Power Cell. Invalid local artwork and audio fell back to the bundled files.
* At 120 FPS, repeating the route after restarting Faithful produced no new notifications. Reimagined earned both independently and loaded a substitute icon and silent 44.1 kHz stereo WAV.
* Jumping and pressing Punch over a Scout Fly crate earned **Buzzin'** at 28. Loading a four-cell Geyser Rock save through the title menu with the normal game archive earned nothing.

The game reads the PNGs in [the trophy artwork folder](../game/assets/jak1/trophies). When editing the matching SVG sources, export each as a transparent 224 × 224 PNG. At 720p, the illustration displays at 56 × 56 and the small cup at 22 × 22. At 2560 × 1440, all seven new notifications matched their illustrations and cups, with a consistent 68-pixel right margin and no inset seam.

The test captured the rendered notifications and measured the mixed effect before silencing output. The effect lasts 0.83 seconds. Speaker playback and exact timing against a PS3 recording remain unverified. The door trigger uses the end of the Blue Eco opening animation.
