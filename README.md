# SISR Auto

A small Windows tray app for [SISR](https://github.com/Alia5/SISR) (Steam Input System Redirector).

SISR lets you use Steam Input with games that are not on Steam, for example games from the Xbox app. If you want a different controller layout for every game, you need one SISR shortcut per game and you have to start the right one by hand. SISR Auto does this for you:

- a game starts → its marker (SISR shortcut) is launched in Steam, with its own controller layout
- the game closes → SISR is closed too

**Honest note:** this app is vibe coded, it was written with Claude. The whole source code is here, so you can read it before you run it.

## Features

- Add and delete markers from the tray menu. They appear in Steam at once, no Steam restart needed.
- Assign a game: pick it from the running programs or choose its .exe.
- The marker gets the cover, background and logo of the game from the Steam store. If the game is not there, it gets a simple cover with the name.
- English and Russian.

## Requirements

- Windows 10 or 11
- Steam
- SISR, installed and started at least once. The original "SISR Marker" shortcut must stay in Steam.

## How to use

1. Unzip to any folder that you will not move, and run `SisrAuto.exe`. There is no installer. The app lives in the tray, maybe under the hidden icons arrow.
2. Right click the icon → **Add marker**.
3. Start your game, then: marker → **Assign a running game** → your game.
4. Marker → **Edit controller layout** to set up the controls in Steam.
5. Turn on **Start with Windows** if you want.

## Good to know

- Do not rename the markers in Steam. Steam stores the layout by name.
- If SISR is already running when the game starts, the app does not touch it and does not launch the marker.
- Games are detected by file name only. Two games with the same `.exe` name look the same to the app.
- The app talks to Steam through its local debugging port (8080), the same way SISR does. It goes online only to the Steam store, to find covers.
- The .exe is not signed, so Windows SmartScreen can show a warning.

To remove the app: turn off **Start with Windows**, delete the markers in the menu, then exit and delete the folder.

## Build

Run `build.ps1`. It uses the C# compiler that is already part of Windows.

## Credits

Big thanks to [Alia5](https://github.com/Alia5) for [SISR](https://github.com/Alia5/SISR). SISR does all the real controller work, this app only starts and stops it. Its source code showed how to add shortcuts to Steam and how to close SISR cleanly. No SISR files are included here.

SISR Auto is not affiliated with SISR, its author, or Valve. Game covers belong to their owners. They are not part of this project, the app downloads them from the Steam store on your PC.

License: MIT
