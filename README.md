# TWO / MICE

**One PC. Two mice. Two cursors.**

![Animated demo: the cursor splits in two, then one draws while the other clicks tiles](docs/demo.gif)

Windows welds every mouse to a single cursor. TwoMice splits it. Plug in a second mouse, press **F9**, and it gets a cursor of its own: a live, colour-inverted twin of the real one. White becomes black, black becomes white, and animated cursors stay animated.

No driver. No admin rights. No third-party code. MIT.

## Install it

1. Install the [.NET Desktop Runtime](https://dotnet.microsoft.com/download/dotnet) x64, version 5 or later, if you don't have it.
2. Unzip TwoMice anywhere, keep its files together, and run `TwoMice.exe`. It isn't signed, so Windows may show a warning the first time.

Windows 10/11, 64-bit.

## Use it

1. Press **Choose**, then click with your second mouse.
2. Press **F9** from anywhere. The window flips from black to white: you have two cursors.
3. Press **F9** again to go back to one.

### How the second mouse clicks

| Mode | What it does |
|---|---|
| **Auto** (default) | Real clicks. Switches to background clicks while a game holds the cursor, or while the main mouse is dragging. |
| **Real clicks** | Works in almost every app. The clicked window takes focus. |
| **Background** | Never takes focus. Some apps ignore these clicks. |

### While gaming

- Play in a **window**, not exclusive fullscreen.
- Turn **raw input off** in the game, otherwise it reads both mice. In Minecraft Java: Options → Controls → Mouse Settings → **Raw Input: OFF**.
- **GT New Horizons** (lwjgl3ify 3.x) reads the mice directly whatever that setting says. Add the small mod from [`mods/gtnh`](mods/gtnh) to your instance's `mods` folder. It makes the game ignore the second mouse while TwoMice is active, and servers don't need it.

## Build it

Windows 10/11 64-bit and the [.NET SDK](https://dotnet.microsoft.com/download) 5 or later.

```powershell
dotnet build -c Release
.\bin\Release\net5.0-windows\TwoMice.exe
```

End-to-end test with simulated mice. Hands off the mice for about 10 seconds:

```powershell
.\bin\Release\net5.0-windows\TwoMice.exe --selftest report.txt
```

To build the GTNH mod, use a JDK between 9 and 21 and an existing Prism Launcher instance (Git Bash):

```bash
JAVA_HOME=/c/path/to/jdk ./mods/gtnh/build.sh "$APPDATA/PrismLauncher" GTNH
```

## How it works

1. A `WH_MOUSE_LL` hook blocks mouse events. Only the main mouse's moves go straight through, while the second mouse is still.
2. Raw Input still receives them, and knows **which** mouse each one came from. The main mouse's blocked events are sent back with `SendInput`, from a separate thread so the hook never waits on itself.
3. The second mouse moves a cursor drawn by the app. It copies the shape of the real cursor, frame by frame, with its colours inverted.
4. For a real click, the Windows cursor is borrowed for an instant and put back. Whatever the main mouse does meanwhile is held, then replayed.

| File | Role |
|---|---|
| `src/MouseEngine.cs` | tells the mice apart |
| `src/ButtonWait.cs` | holds the main mouse for an instant while a click is identified |
| `src/SecondPointer.cs` | second cursor, and how it clicks |
| `src/SystemClicker.cs` | real clicks and hovering by borrowing the cursor |
| `src/Taskbar.cs` | taskbar clicks during a game |
| `src/WindowDrag.cs` | title bars and borders during a game |
| `src/CoveredGame.cs` | keeps the main mouse's clicks in a game covered by another window |
| `src/CursorImage.cs` | reads and inverts any Windows cursor, animated or not |
| `src/InvertedArrow.cs` | inverts the real arrow over window previews |
| `src/CursorOverlay.cs` | draws the second cursor, and the main one while its cursor is borrowed |
| `src/MainForm.cs`, `src/Widgets.cs` | the window |
| `mods/gtnh` | companion mod for GT New Horizons |

## Limits

- Windows has one keyboard focus: typing goes to the last window that took focus.
- While the second mouse drags with real clicks, the main mouse waits.
- Background clicks do nothing in some modern Windows apps, such as Calculator.
- During a game, the second mouse can move, resize, minimize, maximize and close windows, but not snap them to the edges. Dragging a browser tab moves the whole window.
- During a game, taskbar app buttons work without taking focus: click to show, click again to minimize. Start, the clock and tray icons work too, but what they open takes focus, so the game lets go of the cursor. Same for right-click menus.
- Windows only shows hover effects under its one real cursor. The second mouse borrows it while the main mouse is still, so you get hover effects and the right cursor shape. While the main mouse moves, or a game holds the cursor, the second one is a plain arrow without hover effects.
- An app ignores the second mouse? Run `TwoMice.exe --log`, click, and read `%LOCALAPPDATA%\TwoMice\clicks.log`. It stays on your PC.
- Windows running as administrator can't be controlled unless TwoMice is too.
- Over window previews and the Start menu, only the real Windows cursor can be seen, so TwoMice inverts its arrow there for a moment. Other shapes, such as the text cursor, keep their normal colours.
- Games that force raw input will see both mice. Some anti-cheats may reject re-sent input: check your server's rules.
- Windows 11 limits background programs to about 125 mouse reports a second. The main mouse avoids this limit while the second one is still, and always in GTNH with the mod. Otherwise, moves are a bit less smooth while both mice move.
- Over a game that holds the cursor, the second mouse's clicks and wheel are ignored.
- Settings live in `%LOCALAPPDATA%\TwoMice`.

## License

[MIT](LICENSE)
