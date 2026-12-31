#!/usr/bin/env bash
# End-to-end smoke test against the local Jellyfin dev server.
# Requires an already configured .jellyfin-dev state (see README.md), including
# .jellyfin-dev/token, .jellyfin-dev/user-id, and the test-media Movies library.
set -euo pipefail
cd "$(dirname "$0")/.."

state="$PWD/.jellyfin-dev"
base_url="http://127.0.0.1:8096"
server_log="$state/integration-server.log"
plugin_id="991fb59e-b1e1-4d42-b338-f972e9d51085"

if [ ! -f "$state/token" ] || [ ! -f "$state/user-id" ]; then
    echo "Configured dev server state is required: $state/token and $state/user-id are missing." >&2
    echo "Start scripts/jellyfin-dev.sh once and complete setup/library configuration first." >&2
    exit 1
fi

token="$(tr -d '\r\n' < "$state/token")"
user_id="$(tr -d '\r\n' < "$state/user-id")"

if curl --fail --silent "$base_url/System/Info/Public" >/dev/null 2>&1; then
    echo "Port 8096 is already serving Jellyfin; stop the running dev server first." >&2
    exit 1
fi

mkdir -p "$state"/{config,cache,log}
rm -f "$server_log"
bash scripts/jellyfin-dev.sh >"$server_log" 2>&1 &
server_pid=$!

cleanup() {
    if kill -0 "$server_pid" 2>/dev/null; then
        kill "$server_pid" 2>/dev/null || true
        for _ in $(seq 1 20); do
            if ! kill -0 "$server_pid" 2>/dev/null; then
                break
            fi
            sleep 0.5
        done
        kill -9 "$server_pid" 2>/dev/null || true
    fi
    wait "$server_pid" 2>/dev/null || true
}
trap cleanup EXIT

auth_header="Authorization: MediaBrowser Token=\"$token\""

api_get() {
    curl --fail --silent --show-error \
        -H "$auth_header" \
        "$@"
}

api_post() {
    curl --fail --silent --show-error \
        -X POST \
        -H "$auth_header" \
        "$@"
}

for _ in $(seq 1 120); do
    if curl --fail --silent "$base_url/System/Info/Public" >/dev/null 2>&1; then
        break
    fi
    if ! kill -0 "$server_pid" 2>/dev/null; then
        echo "Jellyfin dev server exited during startup. Log:" >&2
        tail -n 80 "$server_log" >&2
        exit 1
    fi
    sleep 1
done

if ! curl --fail --silent "$base_url/System/Info/Public" >/dev/null 2>&1; then
    echo "Jellyfin dev server did not become ready. Log:" >&2
    tail -n 80 "$server_log" >&2
    exit 1
fi

# Wait for the background initial index build to complete.
status_json=""
for _ in $(seq 1 60); do
    status_json="$(api_get "$base_url/CustomSearch/Status" 2>/dev/null || true)"
    if python3 - "$status_json" <<'PY'
import json
import sys
try:
    data = json.loads(sys.argv[1]) if sys.argv[1] else {}
except json.JSONDecodeError:
    data = {}
raise SystemExit(0 if data.get("IsReady") else 1)
PY
    then
        break
    fi
    sleep 1
done

python3 - "$status_json" "$server_log" <<'PY'
import json
import pathlib
import sys

status = json.loads(sys.argv[1]) if sys.argv[1] else {}
log = pathlib.Path(sys.argv[2]).read_text(encoding="utf-8", errors="replace")
assert "Registered 1 external search providers" in log, "CustomSearch provider was not registered"
assert status.get("IsReady") is True, f"engine not ready: {status}"
assert status.get("ChangeWorkerRunning") is True, f"change worker not running: {status}"
assert status.get("ItemCount", 0) >= 5, f"unexpected item count: {status}"
assert status.get("PostingEntryCount", 0) > 0, f"no posting entries: {status}"
print(f"status ok: {status['ItemCount']} items, {status['PostingEntryCount']} posting entries")
PY

search_names() {
    local term="$1"
    local response
    response="$(curl --fail --silent --show-error \
        -G \
        -H "$auth_header" \
        --data-urlencode "searchTerm=$term" \
        --data-urlencode "Recursive=true" \
        --data-urlencode "Limit=50" \
        --data-urlencode "userId=$user_id" \
        "$base_url/Items")"
    python3 - "$response" <<'PY'
import json
import sys
data = json.loads(sys.argv[1])
for item in data.get("Items", []):
    print(item.get("Name", ""))
PY
}

dark_knight_results="$(search_names 'title:"dark knight" -rises')"
if ! printf '%s\n' "$dark_knight_results" | grep -Fxq "The Dark Knight"; then
    echo "Expected The Dark Knight from custom phrase/filter query, got:" >&2
    printf '%s\n' "$dark_knight_results" >&2
    exit 1
fi
if printf '%s\n' "$dark_knight_results" | grep -Fxq "The Dark Knight Rises"; then
    echo "Exclusion did not remove The Dark Knight Rises" >&2
    exit 1
fi
if printf '%s\n' "$dark_knight_results" | grep -Fxq "The Matrix"; then
    echo "Unexpected stray result The Matrix for dark knight query" >&2
    exit 1
fi
echo "search query ok: $dark_knight_results"

genre_results="$(search_names 'genre:action year:1999')"
if ! printf '%s\n' "$genre_results" | grep -Fxq "The Matrix"; then
    echo "Expected The Matrix from genre:action year:1999, got:" >&2
    printf '%s\n' "$genre_results" >&2
    exit 1
fi
echo "criteria query ok: $genre_results"

rebuild_response="$(api_post -o /dev/null -w '%{http_code}' "$base_url/CustomSearch/Rebuild")"
if [ "$rebuild_response" != "204" ]; then
    echo "Rebuild endpoint returned HTTP $rebuild_response instead of 204" >&2
    exit 1
fi
post_rebuild_status="$(api_get "$base_url/CustomSearch/Status")"
python3 - "$post_rebuild_status" <<'PY'
import json
import sys
status = json.loads(sys.argv[1])
assert status.get("IsReady") is True, f"engine not ready after rebuild: {status}"
assert status.get("LastBuildTime"), f"LastBuildTime missing after rebuild: {status}"
print("rebuild endpoint ok")
PY

config_path="$base_url/Plugins/$plugin_id/Configuration"
original_config="$(api_get "$config_path")"
restore_config() {
    api_post -H "Content-Type: application/json" -d "$original_config" "$config_path" >/dev/null 2>&1 || true
}
trap 'restore_config; cleanup' EXIT

disabled_config="$(python3 - "$original_config" <<'PY'
import json
import sys
config = json.loads(sys.argv[1])
config["EnableSearchProvider"] = False
print(json.dumps(config))
PY
)"
api_post -H "Content-Type: application/json" -d "$disabled_config" "$config_path" >/dev/null
disabled_results="$(search_names 'dark')"
if ! printf '%s\n' "$disabled_results" | grep -Fxq "The Dark Knight"; then
    echo "Built-in SQL search fallback did not return The Dark Knight when provider disabled:" >&2
    printf '%s\n' "$disabled_results" >&2
    exit 1
fi
echo "fallback query ok"

restore_config
enabled_results="$(search_names 'title:"dark knight"')"
if ! printf '%s\n' "$enabled_results" | grep -Fxq "The Dark Knight"; then
    echo "Provider did not resume after re-enabling" >&2
    exit 1
fi
echo "integration test passed"
