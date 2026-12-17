#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build
swiftc -O -module-cache-path "$PWD/.build/modules" Scripts/Fixtures.swift -o .build/Fixtures
.build/Fixtures
wc -c fixtures/*
