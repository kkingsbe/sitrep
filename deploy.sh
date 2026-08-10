#!/bin/bash
GAME_ROOT="/d/SteamLibrary/steamapps/common/Nuclear Option"
BUILD_DIR="plugin/bin/Debug"

echo "Deploying to: $GAME_ROOT"

# Create directories if needed
mkdir -p "$GAME_ROOT/BepInEx/plugins"
mkdir -p "$GAME_ROOT/BepInEx/scripts"

# Copy plugin DLLs (excluding onnxruntime)
for f in "$BUILD_DIR"/*.dll; do
    name=$(basename "$f")
    if [[ "$name" != onnxruntime* ]]; then
        cp "$f" "$GAME_ROOT/BepInEx/plugins/"
        echo "  Copied $name -> BepInEx/plugins/"
    fi
done

# Copy Sitrep.dll to scripts for hot-reload
cp "$BUILD_DIR/Sitrep.dll" "$GAME_ROOT/BepInEx/scripts/"
echo "  Copied Sitrep.dll -> BepInEx/scripts/"

# Copy onnxruntime.dll to game root
if [ -f "$BUILD_DIR/onnxruntime.dll" ]; then
    cp "$BUILD_DIR/onnxruntime.dll" "$GAME_ROOT/"
    echo "  Copied onnxruntime.dll -> game root/"
fi

echo "Done."
