#!/usr/bin/env bash
set -euo pipefail
umask 077
work=$(mktemp -d)
cd "$work"
export HOME="$work" XDG_RUNTIME_DIR="$work/runtime" LOOPLET_DIAGNOSTICS=1
mkdir .build "$XDG_RUNTIME_DIR"
log=.build/tdl-check.log
pid=
stop_app() {
    if [[ -n $pid ]]; then
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
        pid=
    fi
}
trap stop_app EXIT

# X11 can expose a non-UTF-8 WM_NAME. Compare against the empty display
# so the root window and any pre-existing X11 windows cannot pass the test.
visible_windows() {
    xdotool search --onlyvisible --name '.*' || true
}

app_window() {
    local id geometry width height
    while read -r id; do
        [[ -n $id ]] || continue
        if grep -Fxq "$id" before; then continue; fi
        geometry=$(xdotool getwindowgeometry --shell "$id") || continue
        width=$(sed -n 's/^WIDTH=//p' <<< "$geometry")
        height=$(sed -n 's/^HEIGHT=//p' <<< "$geometry")
        if ((width >= 800 && height >= 500)); then
            echo "X11 window $id  ${width}x${height}"
            return 0
        fi
    done < <(visible_windows)
    return 1
}

check_window() {
    local state=$1 expected=$2
    : > "$log"
    visible_windows > before
    /app/Looplet &
    pid=$!
    for ((i=0;i<150;i++)); do
        if ! kill -0 "$pid" 2>/dev/null; then break; fi
        if grep -q "desktop $state$" "$log" && [[ $(grep -c 'desktop preview_ok$' "$log") -ge $expected ]] &&
            app_window; then
            sleep 1
            kill -0 "$pid"
            test -s "$XDG_DATA_HOME/Looplet/library.db"
            echo "OK  Avalonia X11 ($state, $expected previews)"
            stop_app
            return
        fi
        sleep 0.2
    done
    cat "$log"
    while read -r id; do xdotool getwindowgeometry "$id" || true; done < <(visible_windows)
    echo "Не удалось подтвердить открытие окна ($state)." >&2
    exit 1
}

test "$(uname -m)" = x86_64
test "$(id -u)" != 0
/usr/bin/script -qefc 'test -t 1' /dev/null
export XDG_DATA_HOME="$work/first"
mkdir "$XDG_DATA_HOME"
check_window setup 0
export XDG_DATA_HOME="$work/collection"
mkdir "$XDG_DATA_HOME"
/checks/Tests --media-smoke "$XDG_DATA_HOME/Looplet"
check_window opened 2
echo 'LINUX SMOKE PASSED'
