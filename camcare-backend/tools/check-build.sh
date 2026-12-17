#!/bin/sh
# Phase 11 build check, run from camcare-backend:  sh tools/check-build.sh
# Runs inside the .NET SDK container (nothing to install on the Mac) and prints:
#   1. any package with a known security advisory (direct or pulled in by another package)
#   2. every compiler and code-analysis warning in a Release build
# Build output goes to bin/ and obj/, which git ignores.
set -e
docker run --rm --pull always -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 sh -c '
  dotnet restore CamCare.slnx -v q >/dev/null
  echo "== Packages with known advisories =="
  dotnet list CamCare.slnx package --vulnerable --include-transitive 2>&1 | grep -E "^Project|>|has no vulnerable" || true
  echo
  echo "== Release build warnings =="
  dotnet build CamCare.slnx -c Release --no-restore -nologo -v q -p:TreatWarningsAsErrors=false 2>&1 \
    | grep -E "warning|error" | sed "s|/src/||; s| \[/src/.*\]||" | sort -u || true
  echo
  echo "== Done =="
'
