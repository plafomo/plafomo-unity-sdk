#!/usr/bin/env bash
# assemble_package.sh — assemble the UPM package/ from src/ + samples/ + upm/,
# then build dist/plafomo-sdk-unity-<version>.tgz (npm-pack style: all files
# under a package/ prefix, which is what UPM "install from tarball" expects).
#
# Usage: bash tools/assemble_package.sh
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

VERSION="$(sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' package/package.json | head -1)"
if [ -z "$VERSION" ]; then
    echo "ERROR: could not read version from package/package.json" >&2
    exit 1
fi
echo "assembling pl.com.plafomo-sdk v$VERSION"

# 1) regenerate the generated parts of package/
rm -rf package/Runtime "package/Samples~"
mkdir -p package/Runtime/Plafomo.Core package/Runtime/Plafomo.Unity

# 2) Core: the SAME pure-C# files the dotnet test harness compiles
cp src/Plafomo.Core/*.cs package/Runtime/Plafomo.Core/
cp upm/Plafomo.Core.asmdef package/Runtime/Plafomo.Core/Plafomo.Core.asmdef

# 3) Unity adapters (+ their notes)
cp src/Plafomo.Unity/*.cs package/Runtime/Plafomo.Unity/
cp src/Plafomo.Unity/README.md package/Runtime/Plafomo.Unity/ADAPTERS.md
cp upm/Plafomo.Unity.asmdef package/Runtime/Plafomo.Unity/Plafomo.Unity.asmdef

# 4) Sample
mkdir -p "package/Samples~"
cp -r samples/ApiKeyDemo "package/Samples~/ApiKeyDemo"

# 5) sanity checks on the assembled layout
test -f package/package.json
test -f package/README.md
test -f package/Runtime/Plafomo.Core/Plafomo.Core.asmdef
test -f package/Runtime/Plafomo.Core/UnlockQueue.cs
test -f package/Runtime/Plafomo.Unity/Plafomo.Unity.asmdef
test -f package/Runtime/Plafomo.Unity/PlafomoSDK.cs
test -f "package/Samples~/ApiKeyDemo/ApiKeyDemo.unity"
test -f "package/Samples~/ApiKeyDemo/ApiKeyDemoRunner.cs"
# no csproj / no test code inside the package
if find package -name '*.csproj' | grep -q .; then echo "ERROR: csproj leaked into package/" >&2; exit 1; fi

# 6) dist tarball (npm-pack style with package/ prefix)
mkdir -p dist
STAGE="$(mktemp -d)"
mkdir -p "$STAGE/package"
cp -r package/. "$STAGE/package/"
rm -f "dist/plafomo-sdk-unity-${VERSION}.tgz"
tar -czf "dist/plafomo-sdk-unity-${VERSION}.tgz" -C "$STAGE" package
rm -rf "$STAGE"

echo "built dist/plafomo-sdk-unity-${VERSION}.tgz"
if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "dist/plafomo-sdk-unity-${VERSION}.tgz"
else
    shasum -a 256 "dist/plafomo-sdk-unity-${VERSION}.tgz"
fi
