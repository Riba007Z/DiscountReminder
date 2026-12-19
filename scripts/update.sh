#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
cd "$ROOT_DIR"

OLD_HEAD="$(git rev-parse HEAD)"
echo "==> Checking for updates on branch apple..."
git pull --ff-only
NEW_HEAD="$(git rev-parse HEAD)"

if [[ "$OLD_HEAD" == "$NEW_HEAD" && -d "$ROOT_DIR/dist/DiscountReminder.app" ]]; then
    echo "==> Already up to date ($NEW_HEAD). Opening app..."
    open "$ROOT_DIR/dist/DiscountReminder.app"
    exit 0
fi

echo "==> New version detected ($OLD_HEAD -> $NEW_HEAD). Rebuilding..."
pkill -x DiscountReminder 2>/dev/null || true
"$SCRIPT_DIR/build-app.sh" --dmg
echo "==> Launching updated DiscountReminder..."
open "$ROOT_DIR/dist/DiscountReminder.app"
