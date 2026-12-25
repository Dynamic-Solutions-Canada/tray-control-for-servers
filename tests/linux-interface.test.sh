#!/usr/bin/env bash
# The Linux interface's own checks, here so that `npm test` finds them (TEST-2).
exec "$(dirname "$0")/../linux/tests/run.sh"
