#!/bin/bash
# Only run on a disposable hosted Mac. Never use a developer's desktop account.
set -euo pipefail
[[ "$GITHUB_ACTIONS" == true && "$ORBIT_RUNNER" == github-hosted && "$RUNNER_OS" == macOS ]]
cd "$(dirname "$0")"
lab=$(mktemp -d "$RUNNER_TEMP/orbit-test.XXXXXX")
mkdir -p "$lab/disk" "$lab/fixture"
if [[ "$(uname -m)" == arm64 ]]; then image=Codex.dmg; else image=Codex-latest-x64.dmg; fi
curl --proto '=https' --proto-redir '=https' -fsSL --max-time 180 --retry 1 \
    "https://persistent.oaistatic.com/codex-app-prod/$image" -o "$lab/installer.dmg"
hdiutil attach -readonly -nobrowse -mountpoint "$lab/disk" "$lab/installer.dmg" >/dev/null
trap 'hdiutil detach "$lab/disk" -quiet' EXIT
apps=("$lab/disk/"*.app)
app="$lab/Codex.app"
ditto "${apps[0]}" "$app"
codesign --verify -R='identifier "com.openai.codex" and anchor apple generic and certificate leaf[subject.OU] = "2DC432GLL2"' "$app"
echo "PASS official desktop code signature"
cli="$app/Contents/Resources/codex"
[[ -x "$cli" ]] || { echo "Bundled CLI unavailable"; exit 1; }
"$cli" --version
python3 -B Tests/SessionFixture.py "$cli" "$lab/fixture"
./build/OrbitTests --client "$lab/fixture" "$app"
