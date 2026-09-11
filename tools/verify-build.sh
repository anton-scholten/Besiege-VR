#!/usr/bin/env bash
#
# Compiles the mod without replacing the shipped assembly. Run after editing any
# .cs file. This is tools/build.sh --check.

exec "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/build.sh" --check
