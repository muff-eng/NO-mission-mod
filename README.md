# Mission Autopilot

A [Nuclear Option](https://store.steampowered.com/app/2168680/Nuclear_Option/) mod that writes mission logic for you.
Place your units in the mission editor, and it creates the objectives and outcomes.

It only uses the game's own objective types, so **people can play your missions without the mod**.

## Install

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, Mono) for the game.
2. Put `MissionAutopilot.dll` in `Nuclear Option/BepInEx/plugins`.
3. Open the mission editor and press **F8**, or click **Autopilot** on the right edge of the screen.

The key and window size can be changed in `BepInEx/config/com.muffeng.missionautopilot.cfg`.

## Use

| Tab | What it does |
| --- | --- |
| **Auto-draft** | Reads everything you placed and writes a whole mission. *Strike*: destroy the enemy, protect your own. *Escalation*: both sides push a front line, nearest targets first. |
| **Recipes** | One building block at a time. Select units in the editor, press **Set**, press **Add to mission**. |
| **Applied** | Lists what the mod added. Each entry can be removed on its own. |
| **Check** | Finds logic that never runs or ends the mission by accident, in hand-made missions too. |

Recipes: destroy to win, capture to win, protect or lose, front line, waves, spawn later, score to win, time limit.
Each one starts at mission start, or after any objective you already have.

Everything shows up as normal objectives named `AUTO1 ...`, which you can edit by hand.
Keep the `AUTO` part of the name, or the **Applied** tab loses track of it. **Save the mission** to keep your changes.

### Good to know

- AI units head for their side's current objectives. A front line therefore steers the AI battle, not just the players.
- Units used in *Waves* or *Spawn later* don't exist until they are spawned.
- An objective runs once. For repeating waves, place a group for each wave.

## Build

Needs the .NET 8 SDK and your own game files: see [lib/README.md](lib/README.md).

```bash
dotnet build src/MissionAutopilot -c Release
dotnet run --project tests/MissionAutopilot.Tests
```

The tests run the game's real objective code (save, load and mission runner) outside Unity, on patched copies of your game files.
They don't cover the window itself.
