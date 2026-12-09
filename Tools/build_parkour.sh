#!/usr/bin/env bash
# Builds the parkour game, installs it on the connected Quest and starts it. Close Unity first.
#   bash Tools/build_parkour.sh            build + install + start
#   bash Tools/build_parkour.sh --check    only check that the scripts compile (about 2-4 minutes)
# Unity exports a Gradle project; we compile it against Android platform 34 because this laptop's
# Android SDK has no platform 32 (the project's target, which stays 32 inside the app).
set -euo pipefail
PROJ="$(cd "$(dirname "$0")/.." && pwd)"
U="/c/Program Files/Unity/Hub/Editor/6000.0.60f1/Editor"
AP="$U/Data/PlaybackEngines/AndroidPlayer"
ADB="$AP/SDK/platform-tools/adb.exe"
EXPORT="$PROJ/Builds/ParkourGradle"
APP="com.DefaultCompany.VRParkour"
mkdir -p "$PROJ/Builds"

if tasklist 2>/dev/null | grep -qi "^Unity.exe"; then
  echo "Unity is open on this project. Close it first (batch mode can't share the project)."; exit 1
fi

if [ "${1:-}" = "--check" ]; then
  echo "Compile check only"
  "$U/Unity.exe" -batchmode -nographics -projectPath "$PROJ" -buildTarget Android -quit \
    -logFile "$PROJ/Builds/compile_check.log" || true
  if grep -E "error CS" "$PROJ/Builds/compile_check.log"; then echo "Compile errors (above)."; exit 1; fi
  echo "No compile errors."; exit 0
fi

echo "[1/5] Unity: build the parkour scene and export the Android project"
"$U/Unity.exe" -batchmode -nographics -projectPath "$PROJ" -buildTarget Android \
  -executeMethod ParkourBuild.BuildFromCommandLine -quit -logFile "$PROJ/Builds/parkour_build.log" \
  || { grep -E "error CS|Parkour:|Exception" "$PROJ/Builds/parkour_build.log" | head -20; exit 1; }
grep -E "Parkour:" "$PROJ/Builds/parkour_build.log" || true

echo "[2/5] Compile against Android platform 34"
cd "$EXPORT"
sed -i 's/^unity.compileSdkVersion=32/unity.compileSdkVersion=34/' gradle.properties
sed -i 's/compileSdk 32/compileSdk 34/' launcher/build.gradle unityLibrary/build.gradle unityLibrary/*/build.gradle 2>/dev/null || true

echo "[3/5] Gradle: package the app"
export JAVA_HOME="$AP/OpenJDK"
"$AP/OpenJDK/bin/java.exe" -classpath "$AP/Tools/gradle/lib/gradle-launcher-8.11.jar" org.gradle.launcher.GradleMain \
  "-Dorg.gradle.jvmargs=-Xmx4096m" assembleRelease -x lintVitalReportRelease -x lintVitalAnalyzeRelease -x lintVitalRelease -x :unityLibrary:verifyReleaseResources \
  > "$PROJ/Builds/parkour_gradle.log" 2>&1 || { grep -E "What went wrong" -A4 "$PROJ/Builds/parkour_gradle.log"; exit 1; }
cp launcher/build/outputs/apk/release/launcher-release.apk "$PROJ/Builds/VRParkour.apk"
ls -la "$PROJ/Builds/VRParkour.apk"

echo "[4/5] Install on the headset"
# Installing closes the running game, so don't do it while someone may be playing.
if [ -n "$("$ADB" shell pidof "$APP" 2>/dev/null | tr -d '\r')" ] && [ "${FORCE_INSTALL:-0}" != "1" ]; then
  echo "NOT INSTALLED: the game is running on the headset. Close it, then: \"$ADB\" install -r Builds/VRParkour.apk"
  exit 0
fi
"$ADB" install -r "$PROJ/Builds/VRParkour.apk"

echo "[5/5] Start the game"
"$ADB" shell am start -n "$APP/com.unity3d.player.UnityPlayerGameActivity"
