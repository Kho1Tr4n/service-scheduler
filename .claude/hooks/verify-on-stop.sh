#!/usr/bin/env bash
# Stop hook: verify the build (and unit tests) before Claude may finish a turn.
# Exit 0 = allow stop. Exit 2 = block stop; stderr is fed back to Claude to report.
# Works in Git Bash on Windows; no jq required.

input=$(cat)

# Already blocked once this turn: allow the stop so a persistent failure cannot loop forever.
if printf '%s' "$input" | grep -Eq '"stop_hook_active"[[:space:]]*:[[:space:]]*true'; then
  exit 0
fi

cd "${CLAUDE_PROJECT_DIR:-.}" || exit 0

# No solution yet: nothing to verify.
sln=$(ls ./*.sln ./*.slnx 2>/dev/null | head -n 1)
[ -z "$sln" ] && exit 0

unit=$(find tests -name '*UnitTests.csproj' 2>/dev/null | head -n 1)
if [ -n "$unit" ]; then
  step="dotnet test $unit"
  out=$(dotnet test "$unit" --nologo 2>&1)
else
  step="dotnet build $sln"
  out=$(dotnet build "$sln" --nologo 2>&1)
fi
status=$?

if [ $status -ne 0 ]; then
  {
    echo "Stop hook: '$step' FAILED (exit $status). Do not claim completion; report this failure to the user."
    printf '%s\n' "$out" | tail -n 40
  } >&2
  exit 2
fi
exit 0
