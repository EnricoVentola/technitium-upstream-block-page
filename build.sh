#!/bin/bash
# Builds UpstreamBlockPage.zip against the DLLs of a running Technitium container.
# Usage: ./build.sh [container-name]   (default: dns)
set -euo pipefail
CONTAINER="${1:-dns}"
cd "$(dirname "$0")"
mkdir -p lib
for f in DnsServerCore.ApplicationCommon TechnitiumLibrary TechnitiumLibrary.Net; do
  docker cp "$CONTAINER:/opt/technitium/dns/$f.dll" lib/
done
rm -rf out UpstreamBlockPage.zip
docker run --rm -v "$PWD":/w -w /w mcr.microsoft.com/dotnet/sdk:10.0 sh -c '
  dotnet publish src -c Release -o out &&
  apt-get update -qq && apt-get install -y -qq zip >/dev/null &&
  cd out && zip -q ../UpstreamBlockPage.zip UpstreamBlockPageApp.dll UpstreamBlockPageApp.deps.json dnsApp.config'
ls -l UpstreamBlockPage.zip
