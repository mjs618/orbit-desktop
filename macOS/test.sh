#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p build
export MACOSX_DEPLOYMENT_TARGET=13.0
xcrun swiftc -swift-version 5 -parse-as-library -D ORBIT_TESTS Sources/*.swift Tests/*.swift -o build/OrbitTests
result=0
./build/OrbitTests --sessions || result=1
./build/OrbitTests || result=1
exit "$result"
