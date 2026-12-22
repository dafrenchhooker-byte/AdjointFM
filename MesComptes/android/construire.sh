#!/bin/sh
# Fabrique MesComptes.apk sans Gradle. Sous Ubuntu : apt install openjdk-17-jdk-headless aapt apksigner zipalign
# dalvik-exchange android-sdk-platform-23
# Usage : construire.sh <clé de signature> <apk produit>   (la clé est créée si elle n'existe pas ; ne pas la mettre dans git)
set -eu
ici=$(cd "$(dirname "$0")" && pwd)
cle=$1
apk=$2
jar=${ANDROID_JAR:-/usr/lib/android-sdk/platforms/android-23/android.jar}
t=$(mktemp -d)
trap 'rm -rf "$t"' EXIT
mkdir -p "$t/classes" "$t/gen"
aapt package -f -m -J "$t/gen" -M "$ici/AndroidManifest.xml" -S "$ici/res" -I "$jar" -F "$t/base.apk"
javac -nowarn --release 8 -encoding utf-8 -classpath "$jar" -d "$t/classes" $(find "$ici/src" "$t/gen" -name '*.java')
dalvik-exchange --dex --output="$t/classes.dex" "$t/classes"
(cd "$t" && zip -q base.apk classes.dex)
zipalign -f -p 4 "$t/base.apk" "$t/aligne.apk"
[ -f "$cle" ] || keytool -genkeypair -keystore "$cle" -storepass mescomptes -keypass mescomptes -alias mc -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=Mes Comptes"
apksigner sign --ks "$cle" --ks-pass pass:mescomptes --out "$apk" "$t/aligne.apk"
apksigner verify "$apk"
