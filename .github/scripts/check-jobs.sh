#!/usr/bin/env bash
# Fails if any test job of this run failed. Mac jobs that never got a machine, because GitHub had none free, only cause a warning.
# Writes macos=true to GITHUB_OUTPUT if the macOS library was built and tested.
set -euo pipefail

jobs_of_run() {
    gh api --paginate "repos/$GITHUB_REPOSITORY/actions/runs/$GITHUB_RUN_ID/jobs" --jq '
        .jobs[] | select(.name | test("test|docker")) |
        if .status != "completed" then "pending"
        elif .conclusion == "success" and all(.steps[]; .conclusion != "failure") then "passed"
        elif (.name | contains("macos")) and (.runner_name // "") == "" and (.steps | length) == 0 then "unavailable"
        else "failed" end + "\t" + .name'
}

# The API can be a few seconds behind.
for _ in {1..12}; do
    jobs=$(jobs_of_run)
    grep -q '^pending' <<< "$jobs" || break
    sleep 5
done
echo "$jobs"

if [ -z "$jobs" ] || grep -qE '^(failed|pending)' <<< "$jobs"; then
    echo "::error::Not all tests passed"
    exit 1
fi

if grep -q '^unavailable' <<< "$jobs"; then
    echo "::warning::GitHub had no Mac available, so some macOS tests were skipped"
fi

if grep -q '^passed.*macos-latest' <<< "$jobs"; then
    echo "macos=true" >> "$GITHUB_OUTPUT"
else
    echo "::warning::There are no macOS packages. Run all jobs again to get them"
fi
