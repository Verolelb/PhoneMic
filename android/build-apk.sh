#!/usr/bin/env bash
# Construit PhoneMic-Android.apk sans Android Studio ni Gradle.
# Requiert : JDK 21+ et Android SDK (platforms;android-35, build-tools;35.0.0).
#   PM_TOOLS=/chemin/vers/outils  (contient jdk/ et sdk/)  ou  ANDROID_HOME + JAVA_HOME
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
SRC="$HERE/app/src/main"
OUT="$HERE/build"
DIST="$ROOT/dist"

# --- Outils ---
if [ -n "${PM_TOOLS:-}" ]; then
  JAVA_HOME="${JAVA_HOME:-$(ls -d "$PM_TOOLS"/jdk/* 2>/dev/null | head -1)}"
  ANDROID_HOME="${ANDROID_HOME:-$PM_TOOLS/sdk}"
fi
[ -n "${JAVA_HOME:-}" ] || { echo "JAVA_HOME manquant"; exit 1; }
[ -n "${ANDROID_HOME:-}" ] || { echo "ANDROID_HOME manquant"; exit 1; }
BT="$ANDROID_HOME/build-tools/35.0.0"
ANDROID_JAR="$ANDROID_HOME/platforms/android-35/android.jar"
[ -x "$BT/aapt2" ] || [ -x "$BT/aapt2.exe" ] || { echo "build-tools 35.0.0 introuvable dans $BT"; exit 1; }
[ -f "$ANDROID_JAR" ] || { echo "android-35 introuvable"; exit 1; }

export JAVA_HOME
export PATH="$JAVA_HOME/bin:$PATH"
RM="rm"; command -v rm >/dev/null || RM="$JAVA_HOME/bin/rm"

exe() { # ajoute .exe / .bat sous Windows (Git Bash)
  if [ -f "$1.exe" ]; then echo "$1.exe"; elif [ -f "$1" ]; then echo "$1"; else echo "$1.bat"; fi
}
AAPT2="$(exe "$BT/aapt2")"
D8="$(exe "$BT/d8")"
ZIPALIGN="$(exe "$BT/zipalign")"
APKSIGNER="$(exe "$BT/apksigner")"

"$RM" -rf "$OUT"
mkdir -p "$OUT/classes" "$OUT/gen" "$OUT/dex" "$DIST"

echo "[1/6] Ressources"
"$AAPT2" compile --dir "$SRC/res" -o "$OUT/res.zip"

echo "[2/6] Liaison"
"$AAPT2" link \
  -o "$OUT/base-unaligned.apk" \
  -I "$ANDROID_JAR" \
  --manifest "$SRC/AndroidManifest.xml" \
  -R "$OUT/res.zip" \
  --java "$OUT/gen" \
  --min-sdk-version 26 --target-sdk-version 35 \
  --version-code 1 --version-name 1.0 \
  --auto-add-overlay

echo "[3/6] Compilation Java"
find "$OUT/gen" "$SRC/java" -name '*.java' -print0 | xargs -0 javac -source 8 -target 8 -Xlint:-options -classpath "$ANDROID_JAR" -d "$OUT/classes" 2>&1 | grep -v 'bootstrap class path' || true
[ -f "$OUT/classes/com/phonemic/app/MicService.class" ] || { echo "Échec de compilation Java"; exit 1; }

echo "[4/6] Conversion DEX"
# Liste de classes au format Windows (d8.bat attend des chemins Windows)
( cd "$OUT/classes" && find . -name '*.class' | sed 's|^\./||' ) | while IFS= read -r f; do cygpath -m "$OUT/classes/$f"; done > "$OUT/classes.txt"
MSYS2_ARG_CONV_EXCL='*' "$D8" --release --min-api 26 --lib "$(cygpath -m "$ANDROID_JAR")" --output "$(cygpath -m "$OUT/dex")" "@$(cygpath -m "$OUT/classes.txt")" 2>&1 | tail -20
[ -f "$OUT/dex/classes.dex" ] || { echo "Échec DEX"; exit 1; }

echo "[5/6] Assemblage"
python - "$OUT/base-unaligned.apk" "$OUT/dex/classes.dex" "$OUT/base.apk" <<'PY'
import sys, zipfile
src, dex, dst = sys.argv[1:4]
with zipfile.ZipFile(src) as zin, zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED) as zout:
    for item in zin.infolist():
        if item.filename == "classes.dex":
            continue
        zout.writestr(item, zin.read(item.filename))
    zout.write(dex, "classes.dex")
PY

"$ZIPALIGN" -f 4 "$OUT/base.apk" "$OUT/aligned.apk"

echo "[6/6] Signature"
KS="$HERE/debug.keystore"
if [ ! -f "$KS" ]; then
  keytool -genkeypair -keystore "$KS" -storepass phonemic -keypass phonemic -alias phonemic \
    -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=PhoneMic, O=PhoneMic, C=FR" >/dev/null 2>&1
fi
"$APKSIGNER" sign --ks "$KS" --ks-pass pass:phonemic --key-pass pass:phonemic \
  --ks-key-alias phonemic --out "$DIST/PhoneMic-Android.apk" "$OUT/aligned.apk"
"$APKSIGNER" verify --print-certs "$DIST/PhoneMic-Android.apk" | head -3
echo "APK prêt : $DIST/PhoneMic-Android.apk"
