#!/usr/bin/env bash
# Builds twomice-gtnh.jar. Usage: JAVA_HOME=<jdk 9 to 21> ./build.sh <PrismLauncher folder> <GTNH instance name>
set -euo pipefail
cd "$(dirname "$0")"
prism=$(cygpath "$1"); mods="$prism/instances/$2/.minecraft/mods"
lwjgl="$prism/libraries/org/lwjgl"
jars=("$lwjgl/lwjgl/3.4.3/lwjgl-3.4.3.jar" "$lwjgl/lwjgl-sdl/3.4.3/lwjgl-sdl-3.4.3.jar" "$mods"/lwjgl3ify-3*.jar
      "$prism"/libraries/net/minecraftforge/forge/1.7.10-*/forge-*-universal.jar)
while IFS= read -r j; do jars+=("$j"); done < <(find "$prism/libraries" -name "log4j-api-*.jar")
cp=""; for j in "${jars[@]}"; do cp+="$(cygpath -w "$j");"; done
rm -rf build && mkdir -p build/classes
"$JAVA_HOME/bin/javac" --release 8 -Xlint:-options -proc:none -cp "$cp" -d build/classes src/twomice/gtnh/*.java
cp resources/mcmod.info build/classes/
"$JAVA_HOME/bin/jar" --create --file build/twomice-gtnh-0.1.0.jar -C build/classes .
echo "built mods/gtnh/build/twomice-gtnh-0.1.0.jar"
