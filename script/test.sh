#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build/native-modules
swiftc -parse-as-library -module-cache-path .build/native-modules Sources/IPv6Check/Interfaces.swift Sources/IPv6Check/Updates.swift Sources/IPv6Check/PortableImage.swift Tests/IPv6CheckTests/Check.swift -o .build/read-only-checks
.build/read-only-checks
