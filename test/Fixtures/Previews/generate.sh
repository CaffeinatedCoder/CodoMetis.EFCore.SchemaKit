#!/usr/bin/env bash
# Writes the snapshots of the published previews (#545): one model per package with every kind of
# declaration and its options, scaffolded by EF Core with THAT version's package from nuget.org.
#
#   test/Fixtures/Previews/generate.sh PostgreSQL 11.0.0-rc.1     # one version, once it is published
#   test/Fixtures/Previews/generate.sh PostgreSQL                 # every version of the package's list
#   test/Fixtures/Previews/generate.sh                            # every version of both packages
#
# The list is PreviewModel.Versions of the package's Generator/Model.cs, where a version is added
# first. preview.1 is on none: its format, v 2, is refused by decision (#9). Packages come from
# nuget.org into a private folder outside the repository, so that nothing built here can stand in
# for a published one, and neither the repository's global.json nor its Directory.Build.props
# applies. SCHEMAKIT_PREVIEWS_WORK names a folder to keep between runs.
#
# The files are checked in as they were written and never edited: they are what a project that
# scaffolded with that version holds, and the tests compile them as they are. A second run changes
# nothing. A version that writes fewer declarations than its list says fails here.
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${SCHEMAKIT_PREVIEWS_WORK:-$(mktemp -d)}
mkdir -p "$work"
work=$(cd "$work" && pwd)
case "$work/" in "$root"/*) echo "The work directory must be outside the repository: $work" >&2; exit 2 ;; esac

export NUGET_PACKAGES=$work/packages
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

cat > "$work/nuget.config" <<CONFIG
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
CONFIG

# write <package> <version>
write() {
  local project=$work/$1/$2
  rm -rf "$project"
  mkdir -p "$project"
  cp "$here/$1/Generator"/*.cs "$here/$1/Generator"/*.csproj "$project/"
  (
    cd "$project"
    dotnet build -p:PreviewVersion="$2" > build.log 2>&1 || { cat build.log >&2; exit 1; }
    dotnet run --no-build -p:PreviewVersion="$2" -- "$2" "$project/snapshot.cs"
  )
  cp "$project/snapshot.cs" "$here/$1/$2.cs"
  echo "$1 $2"
}

packages=(PostgreSQL SqlServer)
if [ $# -gt 0 ]; then packages=("$1"); shift; fi

for package in "${packages[@]}"; do
  if [ $# -gt 0 ]; then
    versions=("$@")
  else
    versions=()
    while read -r version; do versions+=("$version"); done < <(awk '/string\[\] Versions/ { on = 1 } on { print } on && /\];/ { exit }' "$here/$package/Generator/Model.cs" | grep -oE '"[0-9][^"]*"' | tr -d '"')
  fi
  [ ${#versions[@]} -gt 0 ] || { echo "No version of $package to write." >&2; exit 1; }
  for version in "${versions[@]}"; do write "$package" "$version"; done
done
