#!/bin/bash
# Only run on a disposable hosted Mac. Never use a developer's desktop account.
set -euo pipefail
[[ "$GITHUB_ACTIONS" == true && "$ORBIT_RUNNER" == github-hosted && "$RUNNER_OS" == macOS ]]
cd "$(dirname "$0")"
lab=$(mktemp -d /tmp/orbit.XXXXXX)
mkdir -p "$lab/disk" "$lab/fixture"
if [[ "$(uname -m)" == arm64 ]]; then
    image=Codex.dmg
    name=codex-aarch64-apple-darwin
    checksum=c48824462fc57681eafb0925d97b11b589010475613904f570b42fea53e240d5
else
    image=Codex-latest-x64.dmg
    name=codex-x86_64-apple-darwin
    checksum=db0c38713c36199b12e7c8d1629386c35a4ce8f99e1c9ce72f1725a74df67b57
fi
curl --proto '=https' --proto-redir '=https' -fsSL --max-time 180 --retry 1 \
    "https://github.com/openai/codex/releases/download/rust-v0.166.0/$name.tar.gz" -o "$lab/cli.tar.gz"
echo "$checksum  $lab/cli.tar.gz" | shasum -a 256 -c - >/dev/null
tar -xzf "$lab/cli.tar.gz" -C "$lab"
cli="$lab/$name"
"$cli" --version
python3 -B Tests/SessionFixture.py "$cli" "$lab/standalone"
curl --proto '=https' --proto-redir '=https' -fsSL --max-time 180 --retry 1 \
    "https://persistent.oaistatic.com/codex-app-prod/$image" -o "$lab/installer.dmg"
hdiutil attach -readonly -nobrowse -mountpoint "$lab/disk" "$lab/installer.dmg" >/dev/null
trap 'hdiutil detach "$lab/disk" -quiet' EXIT
apps=("$lab/disk/"*.app)
app="$RUNNER_TEMP/Codex.app"
[[ ! -e "$app" ]]
ditto "${apps[0]}" "$app"
codesign --verify -R='identifier "com.openai.codex" and anchor apple generic and certificate leaf[subject.OU] = "2DC432GLL2"' "$app"
echo "PASS official desktop code signature"
/usr/libexec/PlistBuddy -c "Print :LSMinimumSystemVersion" "$app/Contents/Info.plist" || true
ORBIT_WAIT_FOR_WATCH=1 python3 -u -B Tests/SessionFixture.py "$cli" "$lab/fixture" &
fixture=$!
status=0
./build/OrbitTests --client "$lab/fixture" "$app" || status=1
wait "$fixture" || status=1
exit "$status"
