# Once-per-session setup hook for windows-build-tools' vm/app-test/capture-locales.sh (sourced there,
# with the app_test_* helpers loaded): the Windows App Runtime, the newest dev package built from this
# repo (.artifacts/packages, or CAPTURE_MSIX) and the sample servers' SSH config.
here="$(dirname "${BASH_SOURCE[0]}")"
msix="${CAPTURE_MSIX:-$(ls -t .artifacts/packages/*/*-x64.msix | head -1)}"
log "package $(basename "$msix")"

app_test_put_runtime
app_test_put "$msix" app.msix
app_test_run '& C:\apptest\install-package.ps1 -Msix C:\apptest\app.msix' | tr -d '\r' | tail -2
app_test_put "$here/demo/config" ssh-config
app_test_put "$here/demo/capture-demo.json"
app_test_put "$here/shots.ps1"
