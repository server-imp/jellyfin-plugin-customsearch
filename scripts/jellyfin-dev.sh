#!/usr/bin/env bash
# Build the plugin, install it, and run a throwaway Jellyfin server in the foreground.
set -euo pipefail
cd "$(dirname "$0")/.."
state="$PWD/.jellyfin-dev"
plugin="$state/data/plugins/CustomSearch"

if [ "${CUSTOMSEARCH_SKIP_BUILD:-0}" != "1" ]; then
    dotnet publish Jellyfin.Plugin.CustomSearch -c Release -o artifacts
    mkdir -p "$plugin" "$state"/{config,cache,log}
    cp artifacts/Jellyfin.Plugin.CustomSearch.dll "$plugin/"
fi

exec /opt/jellyfin/jellyfin \
    --datadir "$state/data" \
    --configdir "$state/config" \
    --cachedir "$state/cache" \
    --logdir "$state/log" \
    --webdir /opt/jellyfin/jellyfin-web \
    --ffmpeg /usr/bin/ffmpeg
