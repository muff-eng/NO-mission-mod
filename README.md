# Nuclear Option mods

Mods for [Nuclear Option](https://store.steampowered.com/app/2168680/Nuclear_Option/). Use any of them, they don't need each other.

| Mod | What it does |
| --- | --- |
| [Mission Autopilot](src/MissionAutopilot/README.md) | Writes mission logic for you. Place units, and it creates the objectives and outcomes. |
| [Roll Aboard](src/RollAboard/README.md) | Land, open the cargo door, and vehicles drive into the bay and park themselves. |
| [Set Dressing](src/SetDressing/README.md) | Adds every aircraft, vehicle and ship to the editor as a scenery prop. Aircraft props can have any livery and weapons, just for show. |

## Install

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, Mono) for the game.
2. Unzip the modpack into the `Nuclear Option` folder, or put single `.dll` files in `Nuclear Option/BepInEx/plugins`.

## Build

Needs the .NET 8 SDK and your own game files: see [lib/README.md](lib/README.md).

```bash
./pack.sh
dotnet run --project tests/MissionAutopilot.Tests
dotnet run --project tests/RollAboard.Tests
dotnet run --project tests/SetDressing.Tests
```

`pack.sh` builds the mods and puts the modpack in `bin/`.
The tests run the game's real code outside Unity, on patched copies of your game files. They can't cover windows, physics or multiplayer.
