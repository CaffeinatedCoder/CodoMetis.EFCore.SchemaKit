#!/usr/bin/env bash
# The consumer smoke test (#34): the packages as a consumer gets them, every path a consumer has,
# judged by a real PostgreSQL.
#
#   SCHEMAKIT_TEST_PG="Host=localhost;Username=postgres;Password=…;Database=postgres" test/ConsumerSmokeTest/run.sh [feed]
#
# Two invocation modes, as in the 5.x repository. Without an argument it packs both packages from
# this checkout. With a folder of .nupkg files (or SCHEMAKIT_PACKAGES, as the pack checks read it)
# it tests those packages, which is how a release tests what it is about to push. The pack runs on
# the machine's own package cache, before the private one below is set, so that both modes restore
# the consumer into an empty cache: in 5.x a restore that worked only because the pack had filled
# the cache passed one way and failed the other.
#
# The consumers are copied out of test/ConsumerSmokeTest into a temporary folder OUTSIDE the
# repository, so that none of its Directory.Build.props, global.json (copied in on purpose) or
# project references apply. They restore through a private NUGET_PACKAGES and a nuget.config with
# package source mapping: CodoMetis.* from the feed, everything else from nuget.org. Never through
# the machine's global package folder: a scratch package there shadows the published one.
#
# The consumer takes the versions the packages reference: EF Core from the kernel's dependency,
# Npgsql EF from the PostgreSQL package's, and dotnet-ef at EF Core's version as a local tool.
# SMOKE_EF_VERSION and SMOKE_NPGSQL_EF_VERSION put it on another version of either (below).
#
# Every path is judged by the database, never by a script's text and never by an exit code alone:
# Judge/ (Npgsql and nothing else) reads the constraint from pg_constraint and inserts a second,
# overlapping row, which must be refused with 23P01, and a cancelled one, which must not. A generated
# script is applied to an empty database, the idempotent one twice. Scaffolded files are read only
# to say that a migration is empty, or what it holds before the database is asked.
#
# After the judge the consumer asks SchemaKit's own verifier (`App verify`, #30): every path that
# builds the shop's database has to leave one the verifier calls clean, and in the control, where
# the consumer's own differ scaffolded the migration, each declared object has to be missing.
#
# SCHEMAKIT_TEST_PG names the server as the integration tests take it; the script creates its
# databases there under one prefix and drops them all on exit. The first path that does not behave
# stops the run, named, with its log. SMOKE_KEEP=1 keeps the work folder; it is kept on a failure.
#
# SMOKE_BREAK takes one registration away from every path that expects SchemaKit, to show that the
# test fails without it: no-schemakit (no UseSchemaKit()), kernel-only (the kernel's UseSchemaKit()
# on the outer builder in place of the provider's), user-differ (the consumer's own
# IDesignTimeServices registers EF Core's differ). Each must make the run fail. The rows that ask
# for a refusal set their wiring themselves and keep it. The version check has no switch: it is
# shown by taking RequireKernel out of the package's UseSchemaKit(), after which the mixed consumer
# prints REGISTERED.
set -uo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
here=$root/test/ConsumerSmokeTest
started=$SECONDS

if [[ -z ${SCHEMAKIT_TEST_PG:-} ]]; then
  echo "SCHEMAKIT_TEST_PG is not set: every path of this test is judged by a PostgreSQL server." >&2
  exit 2
fi

work=$(mktemp -d "${TMPDIR:-/tmp}/schemakit-smoke.XXXXXX")
work=$(cd "$work" && pwd -P)
case "$work/" in "$(cd "$root" && pwd -P)"/*) echo "The work folder must be outside the repository: $work" >&2; exit 2 ;; esac

prefix="sksmoke_$(date +%s)_$$_"
results=$work/results.md
logs=$work/logs
mkdir -p "$logs"
: > "$results"
judge_dll=
failed=0

export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

finish() {
  if [[ -n $judge_dll ]]; then
    dotnet "$judge_dll" drop-prefix "$prefix" > "$logs/cleanup.txt" 2>&1 || echo "Could not drop the databases $prefix*: $logs/cleanup.txt" >&2
  fi
  if [[ -n ${GITHUB_STEP_SUMMARY:-} ]]; then
    {
      echo "| Path | | Outcome |"
      echo "|---|---|---|"
      cat "$results"
      echo
      echo "$(( SECONDS - started )) s"
    } >> "$GITHUB_STEP_SUMMARY"
  fi
  if [[ $failed == 0 && ${SMOKE_KEEP:-} != 1 ]]; then
    rm -rf "$work"
  else
    echo "Work folder kept: $work" >&2
  fi
}
trap finish EXIT

# ---- reporting --------------------------------------------------------------------------------------

log= ; code=0 ; n=0

ok() { # path, outcome
  printf '| %s | ok | %s |\n' "$1" "$2" >> "$results"
  printf '  ok    %-72s %s\n' "$1" "$2"
}

fail() { # path, why
  failed=1
  printf '| %s | **FAIL** | %s |\n' "$1" "$2" >> "$results"
  printf '  FAIL  %s\n        %s\n' "$1" "$2" >&2
  if [[ -n $log && -f $log ]]; then
    echo "        --- $log (last 40 lines)" >&2
    tail -n 40 "$log" | sed 's/^/        /' >&2
  fi
  echo >&2
  echo "The consumer smoke test failed at: $1 ($(( SECONDS - started )) s)" >&2
  exit 1
}

has()   { local file=$1; shift; for needle in "$@"; do grep -qF -- "$needle" "$file" || return 1; done; }
lacks() { local file=$1; shift; for needle in "$@"; do grep -qF -- "$needle" "$file" && return 1; done; return 0; }

# Runs a command in a folder with its output in the next log file.
in_dir() { # folder, label, command...
  local dir=$1 label=$2; shift 2
  n=$((n + 1))
  log=$logs/$(printf '%03d' "$n")-$label.txt
  (cd "$dir" && "$@") > "$log" 2>&1
  code=$?
}

# `dotnet ef` never builds here: a project is built by `build` after each change of its
# migrations, so a compile error is reported as one and not as "Build failed".
ef()    { local dir=$1; shift; in_dir "$dir" "ef-${1}-${2:-}" dotnet ef "$@" --no-build; }
build() { in_dir "$1" "build-$(basename "$1")" dotnet build; [[ $code == 0 ]] || fail "build $(basename "$1")" "the consumer does not compile"; }
app()   { in_dir "$work/App" "app-$1" dotnet bin/Debug/net11.0/App.dll "$@"; }
judge() { in_dir "$work" "judge-$1" dotnet "$judge_dll" "$@"; }

db() { echo "$prefix$1"; }
connection() { dotnet "$judge_dll" connection "$(db "$1")"; }
use_db() { export SMOKE_DB; SMOKE_DB=$(connection "$1"); }

# A migration file by its name, without the designer file.
migration() { find "$1" -name "*_$2.cs" ! -name '*.Designer.cs' 2>/dev/null | head -n 1; }
# Empty: neither Up nor Down calls the builder.
empty() { [[ -n $1 && -f $1 ]] && ! grep -q 'migrationBuilder\.' "$1"; }

# What the shop's database must hold after every path that builds it: the constraint with its
# condition, the extension it needs, and the behaviour that is the point of it.
sound() { # path, database
  judge check "$(db "$2")" shop
  if [[ $code == 0 ]] && has "$log" \
      'CONSTRAINT public.bookings ex_bookings_room_period: EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&) WHERE (("CancelledOn" IS NULL))' \
      'INDEX public.bookings ix_bookings_cancelled: CREATE INDEX ix_bookings_cancelled ON public.bookings USING btree ("RoomId", "CancelledOn" DESC NULLS LAST) WHERE ("CancelledOn" IS NOT NULL)' \
      "INDEX public.bookings ix_bookings_seats: CREATE INDEX ix_bookings_seats ON public.bookings USING btree ((((details ->> 'Seats'::text))::integer))" \
      'INDEX public.bookings ix_bookings_room_abs: CREATE INDEX ix_bookings_room_abs ON public.bookings USING btree (abs("RoomId"))' \
      'EXTENSION: btree_gist' 'FIRST: accepted' 'OVERLAP: 23P01' 'CANCELLED-OVERLAP: accepted' \
      'TRIGGER public.bookings rc_bookings_cancelled O: CREATE TRIGGER rc_bookings_cancelled BEFORE DELETE ON public.bookings FOR EACH ROW WHEN ((old."CancelledOn" IS NOT NULL)) EXECUTE FUNCTION codometis_row_constraint()' \
      'DELETE-CANCELLED: 23514 rc_bookings_cancelled' 'DELETE-OTHER: 1 deleted' \
      "FUNCTION public.codometis_row_constraint() trigger plpgsql: BEGIN RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = COALESCE(TG_ARGV[0], pg_catalog.format('%s on table %I violates row constraint %I', TG_OP, TG_TABLE_NAME, TG_NAME)), CONSTRAINT = TG_NAME, TABLE = TG_TABLE_NAME, SCHEMA = TG_TABLE_SCHEMA; END" \
      'GUARD: 23514 rc_smoke'; then
    # The same question asked by the consumer itself, of SchemaKit's verifier, from the packed
    # packages: what the path left is what the model declares, each object present.
    local judged=$log
    SMOKE_DB=$(connection "$2") app verify
    if [[ $code == 0 ]] && has "$log" 'VERIFY: clean' "Pg.Exclusion 'ex_bookings_room_period' on bookings of Booking: present" \
        "Pg.Index 'ix_bookings_cancelled' on bookings of Booking: present" \
        "Pg.RowConstraint 'rc_bookings_cancelled' on bookings of Booking: present" \
        "Pg.RowConstraintFunction 'public.codometis_row_constraint' of the model: present" && lacks "$log" 'VERIFY: clean, 0 objects'; then
      log=$judged
      ok "$1" "the constraint, the indexes, the delete guard and its function are in the catalog, and the verifier says so; an overlapping row is refused (23P01), a cancelled one is not, and the delete of a cancelled one is (23514)"
    else
      fail "$1" "the verifier does not report the database as clean"
    fi
  else
    fail "$1" "the database does not hold the constraint, the indexes and the guard, or does not enforce the constraint or the guard"
  fi
}

refused() { # path, message the refusal must carry, migration name that must not exist
  if [[ $code != 0 ]] && has "$log" "$2" && [[ -z ${3:-} || -z $(migration "$work/App/Migrations" "$3") ]]; then
    ok "$1" "refused: …$2…"
  else
    fail "$1" "not refused with '$2' (exit $code)"
  fi
}

# ---- the packages -----------------------------------------------------------------------------------

version=$(dotnet msbuild "$root/src/CodoMetis.EFCore.SchemaKit/CodoMetis.EFCore.SchemaKit.csproj" -getProperty:Version | tr -d '[:space:]')
feed=${1:-${SCHEMAKIT_PACKAGES:-}}
echo "==> CodoMetis.EFCore.SchemaKit $version"
if [[ -z $feed ]]; then
  feed=$work/feed
  for project in "$root"/src/*/*.csproj; do
    in_dir "$root" "pack-$(basename "$project" .csproj)" dotnet pack "$project" -c Release -o "$feed"
    [[ $code == 0 ]] || fail "pack $(basename "$project" .csproj)" "dotnet pack failed"
  done
  echo "    packed from this checkout into $feed"
else
  feed=$(cd "$feed" && pwd -P)
  echo "    the packages in $feed"
fi

# A kernel of another version, for the consumer that mixes the two (#113). Higher than the one under
# test: NuGet refuses a direct reference below a dependency's pin (NU1605) and lets one above it
# through with a warning. Packed from this checkout in both modes, into a folder of its own, since
# a feed that was handed in is not written to.
# A version with a suffix gets one more part. One without has no room for that, since 11.0.0.mixed is
# no version, so it is a prerelease of the next patch.
if [[ $version == *-* ]]; then
  mixed_version=$version.mixed
else
  mixed_version=${version%.*}.$(( ${version##*.} + 1 ))-mixed
fi
mixed_feed=$work/feed-mixed
in_dir "$root" pack-mixed-kernel dotnet pack "$root/src/CodoMetis.EFCore.SchemaKit/CodoMetis.EFCore.SchemaKit.csproj" -c Release -o "$mixed_feed" -p:Version="$mixed_version"
[[ $code == 0 ]] || fail "pack the kernel as $mixed_version" "dotnet pack failed"

kernel_package=$feed/CodoMetis.EFCore.SchemaKit.$version.nupkg
pg_package=$feed/CodoMetis.EFCore.SchemaKit.PostgreSQL.$version.nupkg
[[ -f $kernel_package && -f $pg_package ]] || { log=; fail "the packages" "no $version of both packages in $feed"; }

dependency() { # package, id: the version the nuspec names, without brackets
  unzip -p "$1" '*.nuspec' | grep -o "<dependency id=\"$2\" version=\"[^\"]*\"" | head -n 1 | sed -E 's/.*version="\[?([^],)"]*).*/\1/'
}
ef_version=$(dependency "$kernel_package" Microsoft.EntityFrameworkCore.Relational)
npgsql_ef_version=$(dependency "$pg_package" Npgsql.EntityFrameworkCore.PostgreSQL)
[[ -n $ef_version && -n $npgsql_ef_version ]] || { log=; fail "the packages" "cannot read EF Core's and Npgsql EF's versions from the nuspecs"; }
echo "    EF Core $ef_version, Npgsql EF $npgsql_ef_version"

# SMOKE_NPGSQL_EF_VERSION: the consumer on another Npgsql EF than the PostgreSQL package was built
# with (#276). Every consumer references Npgsql EF itself, so its version alone is changed, and the
# Npgsql driver, the judge's too, is the one it brings. EF Core is SMOKE_EF_VERSION's: with both
# set, a run that fails is told apart by a run with one of them.
if [[ -n ${SMOKE_NPGSQL_EF_VERSION:-} && $SMOKE_NPGSQL_EF_VERSION != "$npgsql_ef_version" ]]; then
  echo "    the consumer references Npgsql EF $SMOKE_NPGSQL_EF_VERSION, over the package's $npgsql_ef_version"
  npgsql_ef_version=$SMOKE_NPGSQL_EF_VERSION
fi

# SMOKE_EF_VERSION: the consumer on another EF Core than the packages were built with, as one is
# that references EF Core directly. Every consumer then references
# Microsoft.EntityFrameworkCore.Relational at that version, and the design package, the host and
# dotnet-ef follow it. Where a package pins EF Core exactly, as a prerelease of Npgsql EF does,
# NuGet answers with NU1608 and builds: the run then says what such a consumer gets, not that the
# packages may reference that version.
ef_direct=
if [[ -n ${SMOKE_EF_VERSION:-} && $SMOKE_EF_VERSION != "$ef_version" ]]; then
  echo "    the consumer references EF Core $SMOKE_EF_VERSION directly, over the packages' $ef_version"
  ef_version=$SMOKE_EF_VERSION
  # Not MixedCentral: its versions are in Directory.Packages.props, and NuGet refuses one on a reference (NU1008).
  ef_direct="<ItemGroup Condition=\"'\$(MSBuildProjectName)' != 'Judge' And '\$(MSBuildProjectName)' != 'MixedCentral'\"><PackageReference Include=\"Microsoft.EntityFrameworkCore.Relational\" Version=\"$ef_version\" /></ItemGroup>"
fi

# From here on, nothing restores into the machine's package folder.
export NUGET_PACKAGES=$work/packages
# The SDK records where a local tool's files are under its home, by tool and version, and keeps an
# entry whose folder is gone: a later run then finds no dotnet-ef (issue 175). A home of the run's
# own goes with the run.
export DOTNET_CLI_HOME=$work/home

cp -R "$here"/. "$work/"
# The SQL Server package's consumers are SqlServer/run.sh's.
rm -rf "$work/run.sh" "$work/SqlServer"
cp "$root/global.json" "$work/global.json"
cat > "$work/nuget.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="schemakit" value="$feed" />
    <add key="schemakit-mixed" value="$mixed_feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="schemakit"><package pattern="CodoMetis.*" /></packageSource>
    <packageSource key="schemakit-mixed"><package pattern="CodoMetis.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
EOF
write_props() { # Npgsql's version, once the consumer has restored it
  cat > "$work/Directory.Build.props" <<EOF
<Project>
  <PropertyGroup>
    <SchemaKitVersion>$version</SchemaKitVersion>
    <MixedKernelVersion>$mixed_version</MixedKernelVersion>
    <EfVersion>$ef_version</EfVersion>
    <NpgsqlEfVersion>$npgsql_ef_version</NpgsqlEfVersion>
    <NpgsqlVersion>$1</NpgsqlVersion>
  </PropertyGroup>
  $ef_direct
</Project>
EOF
}
write_props 0.0.0

echo "==> The consumer, outside the repository: $work"
in_dir "$work" tool-manifest dotnet new tool-manifest --force
in_dir "$work" tool-install dotnet tool install dotnet-ef --version "$ef_version"
[[ $code == 0 ]] || fail "dotnet-ef $ef_version" "the tool does not install"

build "$work/App"
restored=$(find "$NUGET_PACKAGES/codometis.efcore.schemakit.postgresql" -maxdepth 1 -mindepth 1 -type d -exec basename {} \; 2>/dev/null)
if [[ $restored == "$version" ]] && has "$work/App/obj/project.assets.json" "$feed"; then
  ok "restore" "CodoMetis.EFCore.SchemaKit.PostgreSQL $version from the feed, into a private package folder"
else
  fail "restore" "the consumer did not restore $version from $feed (found: ${restored:-nothing})"
fi

if [[ -n $ef_direct ]]; then
  if has "$work/App/obj/project.assets.json" "\"Microsoft.EntityFrameworkCore.Relational/$ef_version\"" "\"Microsoft.EntityFrameworkCore/$ef_version\""; then
    ok "EF Core $ef_version" "the consumer resolved it, over the version the packages reference"
  else
    fail "EF Core $ef_version" "the consumer did not resolve EF Core $ef_version"
  fi
fi

if [[ -n ${SMOKE_NPGSQL_EF_VERSION:-} ]]; then
  if has "$work/App/obj/project.assets.json" "\"Npgsql.EntityFrameworkCore.PostgreSQL/$SMOKE_NPGSQL_EF_VERSION\""; then
    ok "Npgsql EF $SMOKE_NPGSQL_EF_VERSION" "the consumer resolved it"
  else
    fail "Npgsql EF $SMOKE_NPGSQL_EF_VERSION" "the consumer did not resolve Npgsql EF $SMOKE_NPGSQL_EF_VERSION"
  fi
fi

# The judge takes the Npgsql the consumer took.
npgsql_version=$(find "$NUGET_PACKAGES/npgsql" -maxdepth 1 -mindepth 1 -type d -exec basename {} \; | sort -V | tail -n 1)
write_props "$npgsql_version"
build "$work/Judge"
judge_dll=$work/Judge/bin/Debug/net11.0/Judge.dll
judge drop-prefix "$prefix"
[[ $code == 0 ]] || fail "the server" "SCHEMAKIT_TEST_PG does not reach a server"
echo "    judged on PostgreSQL $(dotnet "$judge_dll" version), through Npgsql $npgsql_version"

app_dir=$work/App
migrations=$app_dir/Migrations

# ---- the removals that SchemaKit refuses --------------------------------------------------------------

echo "==> Without the registration"
use_db unwired
export SMOKE_WIRING=none
ef "$app_dir" migrations add Unwired
refused "no UseSchemaKit(): migrations add" "UseSchemaKit() is not on this context's options" Unwired
app ensure-created
refused "no UseSchemaKit(): EnsureCreated()" "UseSchemaKit() is not on this context's options"

export SMOKE_WIRING=kernel
ef "$app_dir" migrations add KernelOnly
refused "the kernel's UseSchemaKit() alone: migrations add" "the registration of CodoMetis.EFCore.SchemaKit.PostgreSQL is not" KernelOnly
app ensure-created
refused "the kernel's UseSchemaKit() alone: EnsureCreated()" "the registration of CodoMetis.EFCore.SchemaKit.PostgreSQL is not"
unset SMOKE_WIRING

# The PostgreSQL package beside a kernel of another version. The build's log has to hold NuGet's
# warning: without it the consumer would have got one kernel after all and the row would test nothing.
build "$work/Mixed"
build_log=$log
in_dir "$work/Mixed" mixed-run dotnet bin/Debug/net11.0/Mixed.dll
if has "$build_log" NU1608 && [[ $code != 0 ]] \
    && has "$log" "CodoMetis.EFCore.SchemaKit.PostgreSQL $version is loaded beside CodoMetis.EFCore.SchemaKit $mixed_version" \
    && lacks "$log" REGISTERED "System.MissingMethodException:"; then
  ok "a kernel of another version beside the package" "NuGet builds the pair with NU1608; refused: …is loaded beside…"
else
  fail "a kernel of another version beside the package" "the pair was not refused with both versions (exit $code; NU1608 in the build: $(has "$build_log" NU1608 && echo yes || echo no))"
fi

# The same pair under central package management with transitive pinning, where the kernel's entry
# alone was raised (#598). A record of what NuGet does, which the README describes: it drops the
# kernel from the graph without a word, and the program ends on the missing assembly. The row fails
# when NuGet warns here, as it does for the pair above; the README's paragraph goes with it then.
build "$work/MixedCentral"
build_log=$log
in_dir "$work/MixedCentral" mixed-central-run dotnet bin/Debug/net11.0/MixedCentral.dll
if lacks "$build_log" "warning NU" && lacks "$work/MixedCentral/obj/project.assets.json" '"CodoMetis.EFCore.SchemaKit/' \
    && [[ $code != 0 ]] && has "$log" "System.IO.FileNotFoundException" "'CodoMetis.EFCore.SchemaKit, Version=" && lacks "$log" REGISTERED; then
  ok "the kernel's central version raised alone" "NuGet drops the kernel without a warning; the program ends on the missing assembly"
else
  fail "the kernel's central version raised alone" "NuGet or the program answers otherwise than the README says (exit $code)"
fi

# A lambda the translator refuses where it is written fails the build, through the analyzer the
# kernel's package carries, in a consumer that references the PostgreSQL package alone (#31). The
# line has to be the refused one: an analyzer that did not run fails the row, and so does one
# that reports the lambda beside it.
in_dir "$work/Refused" build-Refused dotnet build
refused_line=$(grep -n 'REFUSED' "$work/Refused/Model.cs" | cut -d: -f1)
if [[ $code != 0 ]] && has "$log" "Model.cs($refused_line," "error SK2001" \
    && [[ $(grep -oE 'Model\.cs\([0-9]+,[0-9]+\): error SK[0-9]+' "$log" | sort -u | wc -l) -eq 1 ]]; then
  ok "a lambda the translator refuses" "the build fails with SK2001 on its line, and on no other"
else
  fail "a lambda the translator refuses" "the build did not fail with SK2001 on line $refused_line alone (exit $code)"
fi

# ---- design time ----------------------------------------------------------------------------------------

echo "==> Design time, through the host's AddDbContext"
use_db design
ef "$app_dir" migrations add Initial
initial=$(migration "$migrations" Initial)
if [[ $code == 0 && -n $initial ]] && has "$initial" 'CREATE EXTENSION IF NOT EXISTS btree_gist' 'EXCLUDE USING gist' 'ex_bookings_room_period' 'CreateTable('; then
  ok "migrations add" "the table, the extension and the constraint"
else
  fail "migrations add" "the migration does not create the constraint"
fi
build "$app_dir"
cp "$migrations/ShopContextModelSnapshot.cs" "$work/snapshot.before"

ef "$app_dir" migrations add Second
if [[ $code == 0 ]] && empty "$(migration "$migrations" Second)"; then
  ok "migrations add, nothing changed" "an empty migration"
else
  fail "migrations add, nothing changed" "the second migration is not empty"
fi
build "$app_dir"
ef "$app_dir" migrations remove
if [[ $code == 0 && -z $(migration "$migrations" Second) ]] && cmp -s "$work/snapshot.before" "$migrations/ShopContextModelSnapshot.cs"; then
  ok "migrations remove" "the migration is gone, the snapshot is the one before it"
else
  fail "migrations remove" "the migration is still there or the snapshot changed"
fi
build "$app_dir"

ef "$app_dir" migrations has-pending-model-changes
if [[ $code == 0 ]] && has "$log" 'No changes have been made'; then
  ok "has-pending-model-changes" "no changes"
else
  fail "has-pending-model-changes" "exit $code"
fi
SMOKE_MODEL=changed ef "$app_dir" migrations has-pending-model-changes
if [[ $code != 0 ]] && has "$log" 'Changes have been made to the model'; then
  ok "has-pending-model-changes, the condition dropped" "reports the change only SchemaKit sees"
else
  fail "has-pending-model-changes, the condition dropped" "the change is not reported (exit $code)"
fi

# ---- the database ----------------------------------------------------------------------------------------

echo "==> Applied"
use_db update
ef "$app_dir" database update
[[ $code == 0 ]] || fail "database update" "exit $code"
sound "database update" update

ef "$app_dir" database update 0
judge check "$(db update)" shop
if [[ $code == 0 ]] && has "$log" 'CONSTRAINTS: none' 'TABLE: bookings missing'; then
  ok "database update 0" "the table and the constraint are gone"
else
  fail "database update 0" "the database still holds them"
fi
ef "$app_dir" database update
[[ $code == 0 ]] || fail "database update, again" "exit $code"
sound "database update, again" update

ef "$app_dir" migrations script -o "$work/script.sql"
[[ $code == 0 ]] || fail "migrations script" "exit $code"
judge apply "$(db script)" "$work/script.sql" 1
[[ $code == 0 ]] || fail "migrations script, applied to an empty database" "the script does not run"
sound "migrations script, applied to an empty database" script

ef "$app_dir" migrations script --idempotent -o "$work/idempotent.sql"
[[ $code == 0 ]] || fail "migrations script --idempotent" "exit $code"
judge apply "$(db idempotent)" "$work/idempotent.sql" 2
[[ $code == 0 ]] || fail "migrations script --idempotent, applied twice" "the script does not run twice"
sound "migrations script --idempotent, applied twice" idempotent

ef "$app_dir" migrations bundle --force -o "$work/efbundle"
[[ $code == 0 && -x $work/efbundle ]] || fail "migrations bundle" "no bundle was built"
in_dir "$work" efbundle ./efbundle --connection "$(connection bundle)"
[[ $code == 0 ]] || fail "migrations bundle, run" "exit $code"
sound "migrations bundle, run" bundle

# ---- run time ----------------------------------------------------------------------------------------------

runtime() { # label, registration, command, database
  use_db "$4"
  SMOKE_REGISTRATION=$2 app "$3"
  [[ $code == 0 ]] || fail "$1" "exit $code"
  sound "$1" "$4"
}

echo "==> Run time"
runtime "Database.Migrate()" context migrate migrate
runtime "Database.EnsureCreated()" context ensure-created created
runtime "AddDbContextPool: Migrate()" pool migrate pool
runtime "AddDbContextFactory: EnsureCreated()" factory ensure-created factory

for registration in pool factory; do
  SMOKE_REGISTRATION=$registration ef "$app_dir" migrations has-pending-model-changes
  if [[ $code == 0 ]] && has "$log" 'No changes have been made'; then
    ok "has-pending-model-changes through $registration" "no changes"
  else
    fail "has-pending-model-changes through $registration" "exit $code"
  fi
done

# ---- an index built CONCURRENTLY ---------------------------------------------------------------------------

# A statement that runs outside a transaction (#155, #206). Npgsql puts every statement of an
# idempotent script into a DO block, where PostgreSQL refuses this one (25001) while psql goes on:
# the next block records the migration, and the database counts it as applied without its index.
# So that script is not written, and every other path carries the statement. SMOKE_MODEL=concurrent
# adds such an index to the model, in a migration of its own, which this section takes away again.
echo "==> An index built CONCURRENTLY"
export SMOKE_MODEL=concurrent
use_db conc_design
ef "$app_dir" migrations add Concurrent
concurrent=$(migration "$migrations" Concurrent)
if [[ $code == 0 && -n $concurrent ]] && has "$concurrent" 'CREATE INDEX CONCURRENTLY ix_bookings_room ON bookings' 'suppressTransaction: true' \
    ".Annotation(\"CodoMetis:SchemaKit:Object\", \"Pg.Index 'ix_bookings_room' on Booking\")" 'DROP INDEX ix_bookings_room'; then
  ok "concurrently: migrations add" "the statement outside a transaction, and the index it is for"
else
  fail "concurrently: migrations add" "the migration does not build the index concurrently, or does not say which index the statement is for"
fi
build "$app_dir"

built_concurrently() { # path, database
  sound "$1" "$2"
  if has "$log" 'INDEX public.bookings ix_bookings_room: CREATE INDEX ix_bookings_room ON public.bookings USING btree ("RoomId")' && lacks "$log" INVALID; then
    ok "$1: the index built concurrently" "in the catalog, and valid"
  else
    fail "$1: the index built concurrently" "the database lacks the index, or holds it as invalid"
  fi
}

ef "$app_dir" migrations script --idempotent -o "$work/concurrent-idempotent.sql"
if [[ $code != 0 && ! -e $work/concurrent-idempotent.sql ]] && has "$log" "Pg.Index 'ix_bookings_room' on Booking" 'without --idempotent'; then
  ok "concurrently: migrations script --idempotent" "refused, with the index named; no script is written"
else
  fail "concurrently: migrations script --idempotent" "the script was written, or not refused with the index named (exit $code)"
fi

ef "$app_dir" migrations script -o "$work/concurrent.sql"
[[ $code == 0 ]] || fail "concurrently: migrations script" "exit $code"
judge apply-each "$(db conc_script)" "$work/concurrent.sql"
[[ $code == 0 ]] || fail "concurrently: migrations script, applied statement by statement" "the script does not run"
built_concurrently "concurrently: migrations script, applied statement by statement" conc_script

use_db conc_update
ef "$app_dir" database update
[[ $code == 0 ]] || fail "concurrently: database update" "exit $code"
built_concurrently "concurrently: database update" conc_update

ef "$app_dir" migrations bundle --force -o "$work/efbundle-concurrent"
[[ $code == 0 && -x $work/efbundle-concurrent ]] || fail "concurrently: migrations bundle" "no bundle was built"
in_dir "$work" efbundle-concurrent ./efbundle-concurrent --connection "$(connection conc_bundle)"
[[ $code == 0 ]] || fail "concurrently: migrations bundle, run" "exit $code"
built_concurrently "concurrently: migrations bundle, run" conc_bundle

for path in migrate ensure-created; do
  use_db "conc_$path"
  app "$path"
  [[ $code == 0 ]] || fail "concurrently: $path at run time" "exit $code"
  built_concurrently "concurrently: $path at run time" "conc_$path"
done

use_db conc_design
ef "$app_dir" migrations remove
[[ $code == 0 && -z $(migration "$migrations" Concurrent) ]] || fail "concurrently: migrations remove" "exit $code"
unset SMOKE_MODEL
build "$app_dir"

# ---- the compiled model ------------------------------------------------------------------------------------

echo "==> The compiled model"
ef "$app_dir" dbcontext optimize -o CompiledModels -n Shop.CompiledModels
if [[ $code == 0 ]] && grep -rqF 'CodoMetis:SchemaKit' "$app_dir/CompiledModels" && grep -rqF 'CodoMetis:Pg.Exclusion' "$app_dir/CompiledModels"; then
  ok "dbcontext optimize" "the generated model carries the stamp and the declaration"
else
  fail "dbcontext optimize" "the generated model lacks the stamp or the declaration"
fi
build "$app_dir"
app model
if [[ $code == 0 ]] && has "$log" 'MODEL: Shop.CompiledModels.'; then
  ok "the compiled model is the one the context runs on" "$(grep -o 'MODEL: .*' "$log")"
else
  fail "the compiled model is the one the context runs on" "the context does not use it"
fi
runtime "compiled model: Migrate()" context migrate c_migrate
runtime "compiled model: EnsureCreated()" context ensure-created c_created
runtime "compiled model: AddDbContextPool, Migrate()" pool migrate c_pool
runtime "compiled model: AddDbContextFactory, EnsureCreated()" factory ensure-created c_factory

use_db c_update
ef "$app_dir" database update
[[ $code == 0 ]] || fail "compiled model: database update" "exit $code"
sound "compiled model: database update" c_update

ef "$app_dir" migrations has-pending-model-changes
if [[ $code == 0 ]] && has "$log" 'No changes have been made'; then ok "compiled model: has-pending-model-changes" "no changes"
else fail "compiled model: has-pending-model-changes" "exit $code"; fi

ef "$app_dir" migrations add OnCompiled
if [[ $code == 0 ]] && empty "$(migration "$migrations" OnCompiled)"; then ok "compiled model: migrations add" "an empty migration"
else fail "compiled model: migrations add" "the migration is not empty"; fi
build "$app_dir"
ef "$app_dir" migrations remove --force
[[ $code == 0 && -z $(migration "$migrations" OnCompiled) ]] || fail "compiled model: migrations remove" "exit $code"
build "$app_dir"

use_db c_unwired
SMOKE_WIRING=none app ensure-created
refused "compiled model, no UseSchemaKit(): EnsureCreated()" "UseSchemaKit() is not on this context's options"

# ---- a design-time factory, the migrations in an assembly of their own ---------------------------------------

echo "==> IDesignTimeDbContextFactory, migrations apart from the context"
split=$work/Split/Data.Migrations
build "$split"
use_db split
ef "$split" migrations add Initial
initial=$(migration "$split/Migrations" Initial)
if [[ $code == 0 && -n $initial ]] && has "$initial" 'EXCLUDE USING gist' 'ex_bookings_room_period' && [[ -z $(find "$work/Split/Data" -name '*_Initial.cs') ]]; then
  ok "factory, migrations assembly: migrations add" "the constraint, in Data.Migrations"
else
  fail "factory, migrations assembly: migrations add" "the migration does not create the constraint, or is not in Data.Migrations"
fi
build "$split"
ef "$split" migrations add Second
if [[ $code == 0 ]] && empty "$(migration "$split/Migrations" Second)"; then ok "factory, migrations assembly: a second migrations add" "an empty migration"
else fail "factory, migrations assembly: a second migrations add" "the second migration is not empty"; fi
build "$split"
ef "$split" migrations remove
if [[ $code == 0 && -z $(migration "$split/Migrations" Second) ]]; then ok "factory, migrations assembly: migrations remove" "the migration is gone"
else fail "factory, migrations assembly: migrations remove" "exit $code"; fi
build "$split"
ef "$split" database update
[[ $code == 0 ]] || fail "factory, migrations assembly: database update" "exit $code"
sound "factory, migrations assembly: database update" split

# ---- the control: a differ SchemaKit cannot see ----------------------------------------------------------------

# The consumer's own IDesignTimeServices registers EF Core's differ, and EF Core adds it last. Nothing
# can guard that (plan, section 3.2), so the same check that passes above must see the constraint
# missing here: that is what shows the checks read the database.
echo "==> The control: the consumer's own design-time differ"
control=$work/Control
rm -rf "$control"
cp -R "$app_dir" "$control"
rm -rf "$control/Migrations" "$control/CompiledModels" "$control/bin" "$control/obj"
build "$control"
export SMOKE_USER_DIFFER=1
use_db control
ef "$control" migrations add Initial
build "$control"
ef "$control" database update
[[ $code == 0 ]] || fail "control: database update under the consumer's differ" "exit $code"
judge check "$(db control)" shop
if [[ $code == 0 ]] && has "$log" 'CONSTRAINTS: none' 'FUNCTIONS: none' 'OVERLAP: accepted' 'DELETE-CANCELLED: 1 deleted'; then
  ok "control: the consumer's own differ" "SILENT, as known: the table without the constraint and the guard, the overlap accepted, the cancelled booking deleted"
else
  fail "control: the consumer's own differ" "the check did not see the constraint missing"
fi

# What nothing in the pipeline could say, the verifier says of the database: the migration applied,
# the history records it, and each object the model declares is missing.
in_dir "$control" control-verify dotnet bin/Debug/net11.0/App.dll verify
if [[ $code == 0 ]] && has "$log" 'VERIFY: not clean, 6 of 6 objects' \
    "Pg.RowConstraintFunction 'public.codometis_row_constraint' of the model: missing" \
    "Pg.RowConstraint 'rc_bookings_cancelled' on bookings of Booking: missing" \
    "Pg.Exclusion 'ex_bookings_room_period' on bookings of Booking: missing" \
    "Pg.Index 'ix_bookings_cancelled' on bookings of Booking: missing" \
    "Pg.Index 'ix_bookings_seats' on bookings of Booking: missing" \
    "Pg.Index 'ix_bookings_room_abs' on bookings of Booking: missing"; then
  ok "control: the verifier, on what the consumer's own differ left" "each of the six declared objects is reported as missing"
else
  fail "control: the verifier, on what the consumer's own differ left" "the verifier did not report the six declared objects as missing"
fi
unset SMOKE_USER_DIFFER

# ---- a project that comes from 5.x ----------------------------------------------------------------------------

# The snapshot and the migration the published EFCore.ComplexIndexes 5.6.0 scaffolded, as they are,
# in a project that declares the same constraints with SchemaKit (#98).
echo "==> A project that comes from EFCore.ComplexIndexes 5.x"
legacy=$work/Legacy
mkdir -p "$legacy/Migrations"
cp "$root"/test/Fixtures/ComplexIndexes5x/Scaffolded/*.cs "$legacy/Migrations/"
build "$legacy"
use_db legacy

ef "$legacy" migrations has-pending-model-changes
if [[ $code == 0 ]] && has "$log" 'No changes have been made'; then
  ok "5.x: has-pending-model-changes on 5.x's snapshot" "no changes: the declarations are the objects 5.x created"
else
  fail "5.x: has-pending-model-changes on 5.x's snapshot" "exit $code"
fi

ef "$legacy" migrations add Moved
moved=$(migration "$legacy/Migrations" Moved)
if [[ $code == 0 ]] && empty "$moved" && has "$legacy/Migrations/LegacyContextModelSnapshot.cs" 'CodoMetis:Pg.Exclusion' \
    && lacks "$legacy/Migrations/LegacyContextModelSnapshot.cs" 'CustomExclusion:Constraints'; then
  ok "5.x: migrations add" "an empty migration; the snapshot now holds SchemaKit's declarations"
else
  fail "5.x: migrations add" "the first migration after the move is not empty"
fi
build "$legacy"
ef "$legacy" migrations remove
# EF Core writes the snapshot back from the target model of 5.x's migration: 5.x's annotations again.
if [[ $code == 0 && -z $(migration "$legacy/Migrations" Moved) ]] && has "$legacy/Migrations/LegacyContextModelSnapshot.cs" 'CustomExclusion:Constraints' \
    && lacks "$legacy/Migrations/LegacyContextModelSnapshot.cs" 'CodoMetis:Pg.Exclusion'; then
  ok "5.x: migrations remove" "the migration is gone, the snapshot holds 5.x's annotations again"
else
  fail "5.x: migrations remove" "exit $code"
fi
build "$legacy"
ef "$legacy" migrations add Moved
if [[ $code == 0 ]] && empty "$(migration "$legacy/Migrations" Moved)"; then
  ok "5.x: migrations add after the remove" "empty again: the snapshot the remove wrote back is sound"
else
  fail "5.x: migrations add after the remove" "the migration is not empty"
fi
build "$legacy"

export SMOKE_LEGACY=note
ef "$legacy" migrations add Note
note=$(migration "$legacy/Migrations" Note)
if [[ $code == 0 && -n $note ]] && has "$note" 'AddColumn<string>(' 'DropColumn(' 'name: "Note"' \
    && [[ $(grep -c 'migrationBuilder\.' "$note") == 2 ]]; then
  ok "5.x: one more change, migrations add" "Up adds the column, Down drops it, and nothing else"
else
  fail "5.x: one more change, migrations add" "the migration is not the column alone"
fi
build "$legacy"
ef "$legacy" database update
[[ $code == 0 ]] || fail "5.x: database update" "exit $code"
judge check "$(db legacy)" legacy
legacy_constraints=(
  'CONSTRAINT ops.shifts ex_shift_active: EXCLUDE USING gist (worker_id WITH =, during WITH &&) WHERE ((cancelled_on IS NULL)) DEFERRABLE INITIALLY DEFERRED'
  "CONSTRAINT ops.shifts ex_shift_site: EXCLUDE USING gist (worker_id WITH =, site_id WITH =, during WITH &&) WHERE ((kind <> 'draft'::text))"
  'CONSTRAINT public.Booking EX_Booking_RoomId_During: EXCLUDE USING gist ("RoomId" WITH =, "During" WITH &&)'
  'CONSTRAINT public.Lease EX_Lease_lowerCode_Term_Span: EXCLUDE USING gist (lower("Code") WITH =, "Term_Span" WITH &&) DEFERRABLE'
  'CONSTRAINT public.Slot EX_Slot_During: EXCLUDE USING spgist ("During" WITH &&)'
)
if [[ $code == 0 && $(grep -c '^CONSTRAINT ' "$log") == 5 ]] && has "$log" "${legacy_constraints[@]}" 'OVERLAP: 23P01'; then
  ok "5.x: database update, 5.x's migration and the two after it" "the five constraints in pg_constraint; an overlapping booking is refused (23P01)"
else
  fail "5.x: database update, 5.x's migration and the two after it" "the database does not hold the five constraints"
fi
ef "$legacy" database update Moved
judge check "$(db legacy)" legacy
if [[ $code == 0 && $(grep -c '^CONSTRAINT ' "$log") == 5 ]] && has "$log" 'OVERLAP: 23P01'; then
  ok "5.x: database update back to before the change" "the five constraints stay"
else
  fail "5.x: database update back to before the change" "the constraints did not survive the Down"
fi
ef "$legacy" migrations remove
if [[ $code == 0 && -z $(migration "$legacy/Migrations" Note) ]]; then
  ok "5.x: migrations remove of the change" "the migration is gone"
else
  fail "5.x: migrations remove of the change" "exit $code"
fi
build "$legacy"
unset SMOKE_LEGACY
ef "$legacy" migrations has-pending-model-changes
if [[ $code == 0 ]] && has "$log" 'No changes have been made'; then
  ok "5.x: has-pending-model-changes" "no changes"
else
  fail "5.x: has-pending-model-changes" "exit $code"
fi

# ---- a project that comes from 5.x with indexes ---------------------------------------------------------------

# The snapshot and the migration the published 5.6.0 scaffolded for 32 indexes, in a project that
# declares the same indexes with SchemaKit. Ten of the migration's indexes are operations only
# 5.x's own SQL generator rendered, an index on an expression or with a null order (#28): the
# packed package has to replay them, or a 5.x project builds no new database.
echo "==> A project that comes from EFCore.ComplexIndexes 5.x, with indexes on expressions"
legacy_indexes=$work/LegacyIndexes
mkdir -p "$legacy_indexes/Migrations"
cp "$root"/test/Fixtures/ComplexIndexes5x/ScaffoldedIndexes/*.cs "$legacy_indexes/Migrations/"
build "$legacy_indexes"
use_db legacyindexes

ef "$legacy_indexes" migrations has-pending-model-changes
if [[ $code == 0 ]] && has "$log" 'No changes have been made'; then
  ok "5.x indexes: has-pending-model-changes on 5.x's snapshot" "no changes: the declarations are the indexes 5.x created"
else
  fail "5.x indexes: has-pending-model-changes on 5.x's snapshot" "exit $code"
fi

ef "$legacy_indexes" database update
[[ $code == 0 ]] || fail "5.x indexes: database update" "exit $code: 5.x's migration did not apply"
judge check "$(db legacyindexes)" indexes
replayed_indexes=(
  'INDEX public.accounts IX_accounts_lowerTitle: CREATE UNIQUE INDEX "IX_accounts_lowerTitle" ON public.accounts USING btree (lower("Title"))'
  'INDEX public.accounts ux_account_kind_title: CREATE UNIQUE INDEX ux_account_kind_title ON public.accounts USING btree ("Kind", upper("Title") DESC NULLS LAST) WHERE ("Rank" > 0)'
  'INDEX public.accounts IX_accounts_Kind_Rank_Score: CREATE INDEX "IX_accounts_Kind_Rank_Score" ON public.accounts USING btree ("Kind", "Rank" DESC, "Score" NULLS FIRST)'
)
if [[ $code == 0 && $(grep -c '^INDEX ' "$log") == 32 ]] && has "$log" "${replayed_indexes[@]}" 'DUPLICATE: 23505 IX_accounts_lowerTitle'; then
  ok "5.x indexes: database update, 5.x's migration as scaffolded" "the 32 indexes in pg_index, those on an expression among them; a title that differs in case alone is refused (23505)"
else
  fail "5.x indexes: database update, 5.x's migration as scaffolded" "the database does not hold the 32 indexes"
fi

ef "$legacy_indexes" migrations script --output "$work/legacy-indexes.sql"
if [[ $code == 0 ]] && has "$work/legacy-indexes.sql" 'CREATE UNIQUE INDEX "IX_accounts_lowerTitle" ON accounts ((lower("Title")));' \
    && lacks "$work/legacy-indexes.sql" '__requires_UseNpgsqlComplexIndexes__'; then
  ok "5.x indexes: migrations script" "the statement 5.x wrote, and none of the operation's placeholder columns"
else
  fail "5.x indexes: migrations script" "the script does not hold the index as 5.x wrote it"
fi

ef "$legacy_indexes" database update 0
judge check "$(db legacyindexes)" indexes
if [[ $code == 0 && $(grep -c '^INDEX ' "$log") == 0 ]] && has "$log" 'DUPLICATE: no table'; then
  ok "5.x indexes: database update 0" "the way back: the tables are gone"
else
  fail "5.x indexes: database update 0" "the Down of 5.x's migration did not apply"
fi

# ---- the outcome ------------------------------------------------------------------------------------------------

echo
echo "Every path behaved as expected ($(( SECONDS - started )) s)."
