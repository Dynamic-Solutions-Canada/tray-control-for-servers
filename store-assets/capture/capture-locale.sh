# Per-language capture hook for windows-build-tools' vm/app-test/capture-locales.sh (run in a fresh
# bash with set -Eeuo pipefail and the app_test_* helpers, with LOCALE and CAPTURE_OUT set,
# after the language switch, restart and 200% prepare). shots.ps1 captures the five screenshots in this
# language and they are copied to "$CAPTURE_OUT/$LOCALE".
set -e
app_test_run "& C:\\apptest\\shots.ps1 -Locale $LOCALE" | tr -d '\r' | tail -4
for name in 00-tray-dark 01-overview-dark 02-server-dark 03-editor-dark 04-docker-dark; do
    app_test_get "out/$LOCALE/$name.png" "$CAPTURE_OUT/$LOCALE/$name.png"
    app_test_get "out/$LOCALE/$name.json" "$CAPTURE_OUT/$LOCALE/$name.json"
done
app_test_get "out/$LOCALE/shots.txt" "$CAPTURE_OUT/$LOCALE/shots.txt" || true
