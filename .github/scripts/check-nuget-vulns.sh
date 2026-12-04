#!/usr/bin/env bash
# Fails when `dotnet list package --vulnerable --include-transitive --format json`
# output (file argument) reports a High/Critical advisory, an error, or is unusable.
set -euo pipefail
file="${1:?usage: check-nuget-vulns.sh <dotnet-list-json>}"

[ -s "$file" ] || { echo "::error::$file is missing or empty (scan did not run)"; exit 1; }
jq -e '.projects | type == "array"' "$file" >/dev/null \
  || { echo "::error::$file is not valid dotnet list JSON"; exit 1; }

errors=$(jq -r '(.problems // [])[] | select(.level == "error") | .text' "$file")
if [ -n "$errors" ]; then
  echo "::error::dotnet list reported errors:"; echo "$errors"; exit 1
fi

bad=$(jq -r '
  .projects[] | .path as $p | (.frameworks // [])[] | .framework as $f
  | ((.topLevelPackages // []) + (.transitivePackages // []))[]
  | .id as $id | .resolvedVersion as $v
  | (.vulnerabilities // [])[] | select(.severity == "High" or .severity == "Critical")
  | "\($p) [\($f)] \($id) \($v): \(.severity) \(.advisoryurl)"' "$file")
if [ -n "$bad" ]; then
  echo "$bad"; echo "::error::High/Critical NuGet vulnerabilities found"; exit 1
fi
echo "No High/Critical NuGet vulnerabilities."
