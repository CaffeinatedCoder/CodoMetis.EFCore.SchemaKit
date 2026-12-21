#!/usr/bin/env bash
# The newest release of an upstream package within the range one of our packages references it by,
# for the lanes of dotnet.yml that run on it (#230, #276, #498).
#
#   newest-release.sh <name> <package id> <project> <variable>
#
# The version goes into the job's environment under the given variable, which is how the lane's next
# steps get it, and a sentence that says which it is goes to the job's summary. The range is read
# from the project as MSBuild evaluates it, so a floor that moves takes the lanes with it, and the
# releases are nuget.org's answer on the day: no version stands in a file, where nothing would
# raise it, since Dependabot reads no value of a workflow.
#
# The newest release is compared number by number: 11.0.10 is above 11.0.9. A version with a suffix
# is a prerelease and is not taken, and neither is the range's upper end, which the range leaves
# out. The list has unlisted versions too; one that is taken here is one a consumer's lock file can
# still name.
#
# CiInputConventionTests runs each lane's steps that call this, with a list of its own in
# nuget.org's place.
set -euo pipefail

name=$1 package=$2 project=$3 variable=$4

range="$(dotnet msbuild "$project" -getItem:PackageReference \
  | jq -r --arg id "$package" '.Items.PackageReference[] | select(.Identity == $id) | .Version')"

form='^\[([0-9]+\.[0-9]+\.[0-9]+), ?([0-9]+\.[0-9]+\.[0-9]+)\)$'
if [[ ! "$range" =~ $form ]]; then
  echo "::error::$project references $package as '$range', which is no range [floor, ceiling) of two releases. This script reads that form alone."
  exit 1
fi
floor="${BASH_REMATCH[1]}"
ceiling="${BASH_REMATCH[2]}"

id="$(tr '[:upper:]' '[:lower:]' <<<"$package")"
newest="$(curl -fsSL --retry 3 "https://api.nuget.org/v3-flatcontainer/$id/index.json" \
  | jq -r --arg floor "$floor" --arg ceiling "$ceiling" '
      def numbers: split(".") | map(tonumber);
      [ .versions[]
        | select(test("^[0-9]+\\.[0-9]+\\.[0-9]+$"))
        | select(numbers >= ($floor | numbers) and numbers < ($ceiling | numbers)) ]
      | max_by(numbers) // empty')"

if [[ -z "$newest" ]]; then
  echo "::error::nuget.org lists no release of $package in $range, the floor included."
  exit 1
fi

echo "$variable=$newest" >> "$GITHUB_ENV"
if [[ "$newest" == "$floor" ]]; then
  echo "$name \`$newest\` is the newest release in \`$range\` on nuget.org and the packages' floor: for $name this lane runs on the floor." >> "$GITHUB_STEP_SUMMARY"
else
  echo "$name \`$newest\` is the newest release in \`$range\` on nuget.org; the packages' floor is \`$floor\`." >> "$GITHUB_STEP_SUMMARY"
fi
# A line of its own for each: a lane calls this once per package.
echo >> "$GITHUB_STEP_SUMMARY"
