#!/usr/bin/env bash
#
# Fails if any package, direct or transitive, has a known vulnerability. Reads the JSON report instead of
# the exit code, which does not signal a finding.
# Usage:  ./scripts/check-vulnerable.sh [solution or project]     (default: LeakFindr.slnx)
#
set -euo pipefail

target="${1:-LeakFindr.slnx}"

# NuGet's own audit is off for this restore so that the report below always gets to run and name the packages.
dotnet restore "$target" -p:NuGetAudit=false
report=$(dotnet package list --project "$target" --vulnerable --include-transitive --format json --no-restore)

if [[ "$report" != *'"projects"'* ]]; then
    echo "error: no vulnerability report for $target:" >&2
    echo "$report" >&2
    exit 1
fi

# Problems (an unreachable source, say) mean the check did not really run.
if [[ "$report" == *'"vulnerabilities"'* || "$report" == *'"problems"'* ]]; then
    echo "$report"
    echo "error: vulnerable packages, or problems while checking (see the report above)" >&2
    exit 1
fi

echo "No known vulnerable packages in $target."
