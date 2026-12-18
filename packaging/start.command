#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

URL="${DIFFUSION_DECK_URL:-http://127.0.0.1:5050}"
echo "Starting DiffusionDeck on $URL ..."

exec "$SCRIPT_DIR/app/DiffusionDeck.Web" --urls "$URL" --open-browser "$@"
