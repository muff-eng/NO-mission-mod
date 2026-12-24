#!/bin/sh
# Builds every mod and zips them, ready to unpack into the game folder.
set -e
cd "$(dirname "$0")"
plugins=bin/modpack/BepInEx/plugins
rm -rf bin/modpack bin/NuclearOptionModpack.zip
mkdir -p "$plugins"
for mod in MissionAutopilot RollAboard SetDressing; do
  dotnet build "src/$mod" -c Release
  cp "src/$mod/bin/Release/netstandard2.1/$mod.dll" "$plugins"
done
cd bin/modpack
zip -r ../NuclearOptionModpack.zip BepInEx
