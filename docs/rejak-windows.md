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

Profiles live under `.rejak-player/OpenGOAL/jak1/` for Faithful and `.rejak-reimagined/OpenGOAL/jak1/` for Reimagined. The launcher never copies saves between editions. For a 60 Hz display or a slower PC, try **Faithful → Settings → 60 FPS**.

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

## Testing native changes

Run these from the project root in an x64 Developer PowerShell. Tests that take a folder need a new one each time.

```powershell
cmake --build out/build/Release --target rejak-gamepad-test rejak-music-fade-test rejak-trophy-test test_level_unload --parallel 4
& .\out\build\Release\bin\rejak-gamepad-test.exe "out/gamepad-check-$([guid]::NewGuid())"
& .\out\build\Release\bin\rejak-music-fade-test.exe
& .\out\build\Release\bin\rejak-trophy-test.exe "out/trophy-check-$([guid]::NewGuid())"
& .\out\build\Release\bin\test_level_unload.exe
```

* The [controller test](../test/rejak/test_gamepad_input.cpp) uses virtual controllers and a hidden window. It can log that the PS3 driver is unavailable.
* The [music fade test](../test/rejak/test_music_fade.cpp) checks fade lengths at different frame rates without playing audio.
* The [trophy test](../test/rejak/test_rejak_trophies.cpp) covers saving and restoring trophies. Warnings during the blocked-write cases are expected.
* The [level unload test](../test/test_level_unload.cpp) needs the extracted Jak 1 levels. It checks that OpenGL objects are released once.

To compare the display modes from two SDL builds, run the [display check](../test/rejak/check_display_modes.py) with the original DLL first. Add `--refreshes 10` to include simulated display changes.

```powershell
python -B test/rejak/check_display_modes.py path/to/original/SDL3.dll out/build/Release/bin/SDL3.dll
```

### Diagnosing hitches

Set `REJAK_DISPLAY_TIMING=1` before starting the game to log slow frames, broken down into preparation, waiting for game data, rendering, overlay, limiting and presentation. On Windows it also makes SDL report slow display refreshes and window messages on standard error. These spans can nest, so don't add them up. Leave the variable unset for normal play.
