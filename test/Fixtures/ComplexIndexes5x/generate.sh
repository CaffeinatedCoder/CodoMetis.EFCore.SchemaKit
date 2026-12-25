#!/usr/bin/env bash
# Scaffolds the 5.x fixture (#92, #18): a snapshot and a migration as the PUBLISHED
# EFCore.ComplexIndexes.PostgreSQL 5.6.0 writes them, on net10.0 and EF Core 10.
#
#   test/Fixtures/ComplexIndexes5x/generate.sh [work directory]
#
# The work directory must be outside the repository (default: a fresh temporary one): inside it
# the repository's global.json and Directory.Build.props would apply, and the project would stop
# being a 5.x consumer. Packages come from nuget.org into a private folder, so nothing built here
# can stand in for a published one.
#
# The result replaces ../Scaffolded, ../ScaffoldedOtherKinds, ../ScaffoldedTpc, ../ScaffoldedIndexes, ../ScaffoldedConvention, ../ScaffoldedReplay, ../ScaffoldedLeaving, ../ScaffoldedForeignKey and ../ScaffoldedCopyNames. It is checked in and never edited by hand: the tests compile
# these files as they are. EF Core stamps a migration with the time it was added; the name is fixed
# here so that a second run changes nothing else.
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
mkdir -p "$work"
work=$(cd "$work" && pwd)
case "$work/" in "$root"/*) echo "The work directory must be outside the repository: $work" >&2; exit 2 ;; esac

export NUGET_PACKAGES=$work/packages
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

rm -rf "$work/Generator"
cp -R "$here/Generator" "$work/Generator"
cat > "$work/nuget.config" <<CONFIG
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
CONFIG

cd "$work"
dotnet tool install dotnet-ef --version 10.0.15 --tool-path "$work/tools" > "$work/tool.log" 2>&1 || { cat "$work/tool.log"; exit 1; }

dotnet build "$work/Generator/Legacy5x.csproj" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }

# scaffold <context> <folder under this directory> <namespace>
scaffold() {
  "$work/tools/dotnet-ef" migrations add Initial --no-build \
    --project "$work/Generator/Legacy5x.csproj" \
    --context "$1" \
    --namespace "$3" \
    --output-dir "Migrations/$2"

  rm -rf "$here/$2"
  mkdir -p "$here/$2"
  cp "$work/Generator/Migrations/$2"/*_Initial.cs "$here/$2/Initial.cs"
  cp "$work/Generator/Migrations/$2"/*_Initial.Designer.cs "$here/$2/Initial.Designer.cs"
  # With a namespace given, EF Core puts the snapshot in a folder named after it, not beside the migration.
  cp "$(find "$work/Generator" -name "$1ModelSnapshot.cs" -not -path '*/obj/*')" "$here/$2/$1ModelSnapshot.cs"

  # The one thing that differs between two runs: the migration's id carries the time.
  sed -i.bak -E 's/\[Migration\("[0-9]{14}_Initial"\)\]/[Migration("20260101000000_Initial")]/' "$here/$2/Initial.Designer.cs"
  rm "$here/$2/Initial.Designer.cs.bak"
}

# The exclusion constraints, which SchemaKit reads (#92), and the kinds it does not read yet (#93).
scaffold LegacyContext Scaffolded Legacy5x.Migrations
scaffold OtherKindsContext ScaffoldedOtherKinds Legacy5x.Migrations.OtherKinds
# The exclusion constraints of two TPC hierarchies, a copy in every table (#189).
scaffold TpcContext ScaffoldedTpc Legacy5x.Migrations.Tpc
# Every kind of index (#218), and the script 5.x's own generator writes for them: the database as
# 5.x built it comes from the SQL 5.x wrote, never from what SchemaKit makes of the migration.
scaffold IndexesContext ScaffoldedIndexes Legacy5x.Migrations.Indexes
dotnet build "$work/Generator/Legacy5x.csproj" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
"$work/tools/dotnet-ef" migrations script --no-build \
  --project "$work/Generator/Legacy5x.csproj" \
  --context IndexesContext \
  --output "$here/ScaffoldedIndexes/Initial.sql"
# The migration's id carries the time here too.
sed -i.bak -E "s/'[0-9]{14}_Initial'/'20260101000000_Initial'/" "$here/ScaffoldedIndexes/Initial.sql"
rm "$here/ScaffoldedIndexes/Initial.sql.bak"

# The design-time reference is what puts 5.x's differ in front. Without it a migration would be
# EF Core's alone and hold nothing of 5.x's, and the fixture would prove nothing.
grep -q "EXCLUDE USING" "$here/Scaffolded/Initial.cs" \
  || { echo "The migration holds no exclusion constraint: 5.x did not take part." >&2; exit 1; }
grep -q "WITHOUT OVERLAPS" "$here/ScaffoldedOtherKinds/Initial.cs" \
  || { echo "The migration holds no temporal constraint: 5.x did not take part." >&2; exit 1; }
[ "$(grep -c "EXCLUDE USING" "$here/ScaffoldedTpc/Initial.cs")" -ge 8 ] \
  || { echo "The TPC migration holds fewer than eight exclusion constraints: 5.x made no copies." >&2; exit 1; }

[ "$(grep -c "CREATE .*INDEX" "$here/ScaffoldedIndexes/Initial.sql")" -ge 30 ] \
  || { echo "The script holds fewer than thirty indexes: 5.x did not take part." >&2; exit 1; }

# A condition a convention added to every unique index and exclusion constraint (#249), beside a
# condition of the declaration's own, and the script 5.x's own generator writes for the model.
scaffold ConventionContext ScaffoldedConvention Legacy5x.Migrations.Convention
dotnet build "$work/Generator/Legacy5x.csproj" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
"$work/tools/dotnet-ef" migrations script --no-build \
  --project "$work/Generator/Legacy5x.csproj" \
  --context ConventionContext \
  --output "$here/ScaffoldedConvention/Initial.sql"
sed -i.bak -E "s/'[0-9]{14}_Initial'/'20260101000000_Initial'/" "$here/ScaffoldedConvention/Initial.sql"
rm "$here/ScaffoldedConvention/Initial.sql.bak"
grep -q "AND ({DeletedOn} IS NULL)" "$here/ScaffoldedConvention/ConventionContextModelSnapshot.cs" \
  || { echo "The snapshot holds no condition joined to another: the convention did not run." >&2; exit 1; }

# The operations only 5.x's generator rendered (#28), in two migrations, and the scripts 5.x's own
# generator writes for them: Up.sql from nothing to the second migration, Down.sql back to nothing.
# What SchemaKit writes when it replays the two migrations is held against these.
replay=$here/ScaffoldedReplay
rm -rf "$replay" "$work/Generator/Migrations/ScaffoldedReplay"
mkdir -p "$replay"
"$work/tools/dotnet-ef" migrations add Initial --no-build \
  --project "$work/Generator/Legacy5x.csproj" --context ReplayContext \
  --namespace Legacy5x.Migrations.Replay --output-dir Migrations/ScaffoldedReplay
dotnet build "$work/Generator/Legacy5x.csproj" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
LEGACY5X_REPLAY_STEP=2 "$work/tools/dotnet-ef" migrations add Changed --no-build \
  --project "$work/Generator/Legacy5x.csproj" --context ReplayContext \
  --namespace Legacy5x.Migrations.Replay --output-dir Migrations/ScaffoldedReplay
dotnet build "$work/Generator/Legacy5x.csproj" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
LEGACY5X_REPLAY_STEP=2 "$work/tools/dotnet-ef" migrations script --no-build \
  --project "$work/Generator/Legacy5x.csproj" --context ReplayContext --output "$replay/Up.sql"
LEGACY5X_REPLAY_STEP=2 "$work/tools/dotnet-ef" migrations script Changed 0 --no-build \
  --project "$work/Generator/Legacy5x.csproj" --context ReplayContext --output "$replay/Down.sql"
for name in Initial Changed; do
  cp "$work/Generator/Migrations/ScaffoldedReplay"/*_"$name".cs "$replay/$name.cs"
  cp "$work/Generator/Migrations/ScaffoldedReplay"/*_"$name".Designer.cs "$replay/$name.Designer.cs"
done
cp "$(find "$work/Generator" -name "ReplayContextModelSnapshot.cs" -not -path '*/obj/*')" "$replay/ReplayContextModelSnapshot.cs"
# The migrations' ids carry the time, in the attribute and in the scripts.
sed -i.bak -E 's/[0-9]{14}_Initial/20260101000000_Initial/g; s/[0-9]{14}_Changed/20260102000000_Changed/g' \
  "$replay"/*.Designer.cs "$replay"/*.sql
rm "$replay"/*.bak

[ "$(grep -c "CustomIndex:IndexParts" "$replay/Initial.cs")" -ge 10 ] \
  || { echo "The first migration holds fewer than ten operations with index parts: 5.x did not take part." >&2; exit 1; }
grep -q "CustomIndex:IndexParts" "$replay/Changed.cs" \
  || { echo "The second migration holds no operation with index parts." >&2; exit 1; }

# What 5.6.0 scaffolds and a declaration of SchemaKit is refused for (#545), an entity type for
# each, and the script 5.x's own generator wrote: that the objects are ones a database has.
scaffold LeavingContext ScaffoldedLeaving Legacy5x.Migrations.Leaving
dotnet build "$work/Generator/Legacy5x.csproj" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
"$work/tools/dotnet-ef" migrations script --no-build \
  --project "$work/Generator/Legacy5x.csproj" \
  --context LeavingContext \
  --output "$work/Leaving.sql"
# The migration's id carries the time here too.
sed -E "s/'[0-9]{14}_Initial'/'20260101000000_Initial'/" "$work/Leaving.sql" > "$here/ScaffoldedLeaving/Initial.sql"
[ "$(grep -cE "CREATE INDEX|EXCLUDE USING" "$here/ScaffoldedLeaving/Initial.sql")" -eq 15 ] \
  || { echo "The script holds other than twelve indexes and constraints and a copy of three: 5.x did not take part." >&2; exit 1; }
grep -q "~" "$here/ScaffoldedLeaving/Initial.sql" \
  || { echo "No copy has a shortened name." >&2; exit 1; }

# A temporal foreign key and the migration that takes it out (#478), which is the way over 5.6.0 for
# a project whose snapshot holds one.
foreign_key=$here/ScaffoldedForeignKey
rm -rf "$foreign_key" "$work/Generator/Migrations/ScaffoldedForeignKey"
mkdir -p "$foreign_key"
"$work/tools/dotnet-ef" migrations add Initial --no-build \
  --project "$work/Generator/Legacy5x.csproj" --context ForeignKeyContext \
  --namespace Legacy5x.Migrations.ForeignKey --output-dir Migrations/ScaffoldedForeignKey
dotnet build "$work/Generator/Legacy5x.csproj" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
LEGACY5X_FOREIGN_KEY_STEP=2 "$work/tools/dotnet-ef" migrations add Removed --no-build \
  --project "$work/Generator/Legacy5x.csproj" --context ForeignKeyContext \
  --namespace Legacy5x.Migrations.ForeignKey --output-dir Migrations/ScaffoldedForeignKey
for name in Initial Removed; do
  cp "$work/Generator/Migrations/ScaffoldedForeignKey"/*_"$name".cs "$foreign_key/$name.cs"
  cp "$work/Generator/Migrations/ScaffoldedForeignKey"/*_"$name".Designer.cs "$foreign_key/$name.Designer.cs"
done
cp "$(find "$work/Generator" -name "ForeignKeyContextModelSnapshot.cs" -not -path '*/obj/*')" "$foreign_key/ForeignKeyContextModelSnapshot.cs"
sed -i.bak -E 's/[0-9]{14}_Initial/20260101000000_Initial/g; s/[0-9]{14}_Removed/20260102000000_Removed/g' "$foreign_key"/*.Designer.cs
rm "$foreign_key"/*.bak
grep -q "PERIOD" "$foreign_key/Initial.cs" \
  || { echo "The first migration holds no temporal foreign key: 5.x did not take part." >&2; exit 1; }

# The names 5.6.0 gave the copies in a hundred TPC hierarchies (#545), from its own script for each.
rm -rf "$here/ScaffoldedCopyNames"
mkdir -p "$here/ScaffoldedCopyNames"
dotnet run --no-build --project "$work/Generator/Legacy5x.csproj" -- copy-names "$here/ScaffoldedCopyNames/names.jsonl"
grep -q "~1" "$here/ScaffoldedCopyNames/names.jsonl" \
  || { echo "No two names were cut to one: 5.x did not take part." >&2; exit 1; }
# And in the hierarchies where only the order of the tables and of the names says which copy is which (#663).
dotnet run --no-build --project "$work/Generator/Legacy5x.csproj" -- ordered-copy-names "$here/ScaffoldedCopyNames/ordered.jsonl"
[ "$(grep -c "~2" "$here/ScaffoldedCopyNames/ordered.jsonl")" -ge 4 ] \
  || { echo "The copies of two tables were not told apart in one pass: 5.x did not take part." >&2; exit 1; }

echo "Scaffolded into $here/Scaffolded"
