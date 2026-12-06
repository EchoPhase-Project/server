#!/usr/bin/env bash
# The AsyncAPI CLI, one version for every caller (asyncapi:validate,
# contract-check.sh, the GitHub workflows):
#   scripts/asyncapi.sh validate artifacts/asyncapi.json
#   scripts/asyncapi.sh diff old/asyncapi.json artifacts/asyncapi.json --type breaking
# It runs through npx and needs Node.js 24.11 or newer (the CLI's engines).
# CI=true keeps its usage metrics off; GitHub Actions sets it.
set -euo pipefail
exec npx --yes @asyncapi/cli@6.3.1 "$@"
