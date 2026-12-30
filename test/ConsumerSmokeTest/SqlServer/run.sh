#!/usr/bin/env bash
# The consumer smoke test of the SQL Server package (#381): the packages as a consumer gets them,
# every path a consumer has, judged by a real SQL Server.
#
#   SCHEMAKIT_TEST_MSSQL="Server=localhost,1433;User Id=sa;Password=…;TrustServerCertificate=True" test/ConsumerSmokeTest/SqlServer/run.sh [feed]
#
# The PostgreSQL package's is test/ConsumerSmokeTest/run.sh, and this one is built the same way:
# read that script's head for why. Without an argument it packs every package from this checkout;
# with a folder of .nupkg files (or SCHEMAKIT_PACKAGES) it tests those, which is how a release tests
# what it is about to push. The consumers are copied out of test/ConsumerSmokeTest/SqlServer into a
# temporary folder OUTSIDE the repository and restore through a private NUGET_PACKAGES and a
# nuget.config with package source mapping: CodoMetis.* from the feed, everything else from nuget.org.
#
# The consumer takes the versions the packages reference: EF Core and its SQL Server provider from
# the kernel's dependency, and dotnet-ef at EF Core's version as a local tool.
#
# Every path is judged by the database, never by a script's text and never by an exit code alone:
# Judge/ (Microsoft.Data.SqlClient and nothing else) reads the indexes from sys.indexes, inserts a
# second room with the same number and a second booking of a room for the same start, which must
# both be refused with Msg 2601 by the index that is there for it, and a cancelled booking for the
# same start, which must not. A generated script is applied to an empty database batch by batch, as
# sqlcmd sends it, and the idempotent one twice.
#
# A project that comes from 5.x (#419) starts from the snapshot and the migration the published
# EFCore.ComplexIndexes.SqlServer 5.6.0 scaffolded (test/Fixtures/ComplexIndexes5xSqlServer), with
# the same indexes declared with SchemaKit: the packed package has to read 5.x's annotations.
#
# The verifier has no probe for SQL Server in 11.0.0: `App verify` has to report every declared
# index as unverifiable, and open no connection for it.
#
# SCHEMAKIT_TEST_MSSQL names the server as the integration tests take it; the script creates its
# databases there under one prefix and drops them all on exit. The first path that does not behave
# stops the run, named, with its log. SMOKE_KEEP=1 keeps the work folder; it is kept on a failure.
#
# SMOKE_BREAK takes one registration away from every path that expects SchemaKit, to show that the
# test fails without it: no-schemakit (no UseSchemaKit()), kernel-only (the kernel's UseSchemaKit()
# on the outer builder in place of the provider's), user-differ (the consumer's own
# IDesignTimeServices registers EF Core's differ). Each must make the run fail. The rows that ask
# for a refusal set their wiring themselves and keep it.
set -uo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)
here=$root/test/ConsumerSmokeTest/SqlServer
started=$SECONDS

if [[ -z ${SCHEMAKIT_TEST_MSSQL:-} ]]; then
  echo "SCHEMAKIT_TEST_MSSQL is not set: every path of this test is judged by a SQL Server." >&2
  exit 2
fi

work=$(mktemp -d "${TMPDIR:-/tmp}/schemakit-smoke-sqlserver.XXXXXX")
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
      echo "| Path (SQL Server) | | Outcome |"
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
  echo "The consumer smoke test of SQL Server failed at: $1 ($(( SECONDS - started )) s)" >&2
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

# What the shop's database must hold after every path that builds it, as sys.indexes states it,
# and the behaviour that is the point of it.
expected=(
  'INDEX dbo.bookings ix_bookings_cancelled: NONCLUSTERED (RoomId, CancelledOn DESC) INCLUDE (Guest) WHERE ([CancelledOn] IS NOT NULL)'
  'INDEX dbo.bookings ux_bookings_room_start: NONCLUSTERED UNIQUE (RoomId, Start) WHERE ([CancelledOn] IS NULL)'
  'INDEX dbo.rooms cx_rooms_floor: CLUSTERED (Floor, Number) COMPRESSION PAGE'
  'INDEX dbo.rooms ux_rooms_number: NONCLUSTERED UNIQUE (Number) FILLFACTOR 80'
  'KEY dbo.rooms PK_rooms: NONCLUSTERED'
  'ROOM: accepted' 'ROOM-AGAIN: Msg 2601 ux_rooms_number'
  'FIRST: accepted' 'DOUBLE: Msg 2601 ux_bookings_room_start' 'CANCELLED-DOUBLE: accepted'
)

sound() { # path, database
  judge check "$(db "$2")"
  if [[ $code == 0 && $(grep -c '^INDEX ' "$log") == 4 ]] && has "$log" "${expected[@]}"; then
    ok "$1" "the four indexes in sys.indexes; a second room number and a second booking of a start are refused (Msg 2601), a cancelled one is not"
  else
    fail "$1" "the database does not hold the four indexes, or does not enforce them"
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
echo "==> CodoMetis.EFCore.SchemaKit.SqlServer $version"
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

# A kernel of another version, for the consumer that mixes the two (#113), packed from this checkout
# in both modes into a folder of its own, since a feed that was handed in is not written to.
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
sqlserver_package=$feed/CodoMetis.EFCore.SchemaKit.SqlServer.$version.nupkg
[[ -f $kernel_package && -f $sqlserver_package ]] || { log=; fail "the packages" "no $version of the kernel and the SQL Server package in $feed"; }

dependency() { # package, id: the version the nuspec names, without brackets
  unzip -p "$1" '*.nuspec' | grep -o "<dependency id=\"$2\" version=\"[^\"]*\"" | head -n 1 | sed -E 's/.*version="\[?([^],)"]*).*/\1/'
}
ef_version=$(dependency "$kernel_package" Microsoft.EntityFrameworkCore.Relational)
provider_version=$(dependency "$sqlserver_package" Microsoft.EntityFrameworkCore.SqlServer)
[[ -n $ef_version && -n $provider_version ]] || { log=; fail "the packages" "cannot read EF Core's and its SQL Server provider's versions from the nuspecs"; }
[[ $ef_version == "$provider_version" ]] || { log=; fail "the packages" "the kernel takes EF Core from $ef_version and the SQL Server package its provider from $provider_version"; }
echo "    EF Core and its SQL Server provider $ef_version"

# SMOKE_EF_VERSION: the consumer on another EF Core than the packages were built with, as in run.sh.
if [[ -n ${SMOKE_EF_VERSION:-} && $SMOKE_EF_VERSION != "$ef_version" ]]; then
  echo "    the consumer references EF Core $SMOKE_EF_VERSION directly, over the packages' $ef_version"
  ef_version=$SMOKE_EF_VERSION
fi

# From here on, nothing restores into the machine's package folder.
export NUGET_PACKAGES=$work/packages
export DOTNET_CLI_HOME=$work/home

cp -R "$here"/. "$work/"
rm -f "$work/run.sh"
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
write_props() { # SqlClient's version, once the consumer has restored it
  cat > "$work/Directory.Build.props" <<EOF
<Project>
  <PropertyGroup>
    <SchemaKitVersion>$version</SchemaKitVersion>
    <MixedKernelVersion>$mixed_version</MixedKernelVersion>
    <EfVersion>$ef_version</EfVersion>
    <SqlClientVersion>$1</SqlClientVersion>
  </PropertyGroup>
</Project>
EOF
}
write_props 0.0.0

echo "==> The consumer, outside the repository: $work"
in_dir "$work" tool-manifest dotnet new tool-manifest --force
in_dir "$work" tool-install dotnet tool install dotnet-ef --version "$ef_version"
[[ $code == 0 ]] || fail "dotnet-ef $ef_version" "the tool does not install"

build "$work/App"
restored=$(find "$NUGET_PACKAGES/codometis.efcore.schemakit.sqlserver" -maxdepth 1 -mindepth 1 -type d -exec basename {} \; 2>/dev/null)
if [[ $restored == "$version" ]] && has "$work/App/obj/project.assets.json" "$feed"; then
  ok "restore" "CodoMetis.EFCore.SchemaKit.SqlServer $version from the feed, into a private package folder"
else
  fail "restore" "the consumer did not restore $version from $feed (found: ${restored:-nothing})"
fi

if [[ -n ${SMOKE_EF_VERSION:-} ]]; then
  if has "$work/App/obj/project.assets.json" "\"Microsoft.EntityFrameworkCore.SqlServer/$ef_version\"" "\"Microsoft.EntityFrameworkCore/$ef_version\""; then
    ok "EF Core $ef_version" "the consumer resolved it, over the version the packages reference"
  else
    fail "EF Core $ef_version" "the consumer did not resolve EF Core $ef_version"
  fi
fi

# The judge takes the SqlClient the consumer took.
sqlclient_version=$(find "$NUGET_PACKAGES/microsoft.data.sqlclient" -maxdepth 1 -mindepth 1 -type d -exec basename {} \; | sort -V | tail -n 1)
write_props "$sqlclient_version"
build "$work/Judge"
judge_dll=$work/Judge/bin/Debug/net11.0/Judge.dll
judge drop-prefix "$prefix"
[[ $code == 0 ]] || fail "the server" "SCHEMAKIT_TEST_MSSQL does not reach a server"
echo "    judged on SQL Server $(dotnet "$judge_dll" version), through Microsoft.Data.SqlClient $sqlclient_version"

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
refused "the kernel's UseSchemaKit() alone: migrations add" "the registration of CodoMetis.EFCore.SchemaKit.SqlServer is not" KernelOnly
app ensure-created
refused "the kernel's UseSchemaKit() alone: EnsureCreated()" "the registration of CodoMetis.EFCore.SchemaKit.SqlServer is not"
unset SMOKE_WIRING

# The SQL Server package beside a kernel of another version. The build's log has to hold NuGet's
# warning: without it the consumer would have got one kernel after all and the row would test nothing.
build "$work/Mixed"
build_log=$log
in_dir "$work/Mixed" mixed-run dotnet bin/Debug/net11.0/Mixed.dll
if has "$build_log" NU1608 && [[ $code != 0 ]] \
    && has "$log" "CodoMetis.EFCore.SchemaKit.SqlServer $version is loaded beside CodoMetis.EFCore.SchemaKit $mixed_version" \
    && lacks "$log" REGISTERED "System.MissingMethodException:"; then
  ok "a kernel of another version beside the package" "NuGet builds the pair with NU1608; refused: …is loaded beside…"
else
  fail "a kernel of another version beside the package" "the pair was not refused with both versions (exit $code; NU1608 in the build: $(has "$build_log" NU1608 && echo yes || echo no))"
fi

# A lambda the translator refuses where it is written fails the build, through the analyzer the
# kernel's package carries, under the SQL Server package's marker, in a consumer that references
# the SQL Server package alone (#31, #379). The line has to be the refused one.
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
if [[ $code == 0 && -n $initial ]] && has "$initial" 'CREATE CLUSTERED INDEX [cx_rooms_floor]' \
    "EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX [ux_bookings_room_start] ON [bookings] ([RoomId], [Start]) WHERE [CancelledOn] IS NULL')" 'CreateTable('; then
  ok "migrations add" "the tables and the four indexes, the filtered ones inside EXEC"
else
  fail "migrations add" "the migration does not create the indexes"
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
judge check "$(db update)"
if [[ $code == 0 ]] && has "$log" 'INDEXES: none' 'TABLE: bookings missing'; then
  ok "database update 0" "the tables and the indexes are gone"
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

# What the package's README says of sqlcmd: started without -I, its session has QUOTED_IDENTIFIER
# off, and SQL Server refuses to create a filtered index there (Msg 1934). A record: when the server
# or EF Core's script changes that, the README's sentence goes.
judge apply "$(db quoted_off)" "$work/script.sql" 1 off
if [[ $code != 0 ]] && has "$log" 'Msg 1934' 'QUOTED_IDENTIFIER'; then
  ok "migrations script, with QUOTED_IDENTIFIER off" "refused (Msg 1934), as sqlcmd without -I runs it"
else
  fail "migrations script, with QUOTED_IDENTIFIER off" "not refused with Msg 1934 (exit $code): the README's advice on sqlcmd -I is no longer what the server says"
fi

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

# The verifier reads PostgreSQL's catalog alone in 11.0.0: every declared index of SQL Server is
# unverifiable, never present, and nothing is asked of the server for it.
use_db migrate
app verify
if [[ $code == 0 ]] && has "$log" 'VERIFY: not clean, 4 of 4 objects' 'CONNECTION: Closed' \
    "SqlServer.Index 'ux_bookings_room_start' on bookings of Booking: unverifiable" \
    "SqlServer.Index 'cx_rooms_floor' on rooms of Room: unverifiable" && lacks "$log" ': present'; then
  ok "VerifySchemaKitAsync()" "each of the four indexes unverifiable, and no connection opened"
else
  fail "VerifySchemaKitAsync()" "the verifier does not report the four indexes as unverifiable, or opened a connection"
fi

# ---- the compiled model ------------------------------------------------------------------------------------

echo "==> The compiled model"
ef "$app_dir" dbcontext optimize -o CompiledModels -n Shop.CompiledModels
if [[ $code == 0 ]] && grep -rqF 'CodoMetis:SchemaKit' "$app_dir/CompiledModels" && grep -rqF 'CodoMetis:SqlServer.Index' "$app_dir/CompiledModels"; then
  ok "dbcontext optimize" "the generated model carries the stamp and the declarations"
else
  fail "dbcontext optimize" "the generated model lacks the stamp or the declarations"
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
if [[ $code == 0 && -n $initial ]] && has "$initial" 'CREATE CLUSTERED INDEX [cx_rooms_floor]' 'ux_bookings_room_start' && [[ -z $(find "$work/Split/Data" -name '*_Initial.cs') ]]; then
  ok "factory, migrations assembly: migrations add" "the indexes, in Data.Migrations"
else
  fail "factory, migrations assembly: migrations add" "the migration does not create the indexes, or is not in Data.Migrations"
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
# can guard that (plan, section 3.2), so the same check that passes above must see the indexes
# missing here: that is what shows the checks read the database. On SQL Server the verifier cannot
# say it either, since it has no probe here.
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
judge check "$(db control)"
if [[ $code == 0 ]] && has "$log" 'INDEXES: none' 'KEY dbo.rooms PK_rooms: NONCLUSTERED' 'ROOM-AGAIN: accepted' 'DOUBLE: accepted'; then
  ok "control: the consumer's own differ" "SILENT, as known: the tables without the indexes, the second room number and the double booking accepted"
else
  fail "control: the consumer's own differ" "the check did not see the indexes missing"
fi
unset SMOKE_USER_DIFFER

# ---- a project that comes from 5.x --------------------------------------------------------------------------------

# The snapshot and the migration the published EFCore.ComplexIndexes.SqlServer 5.6.0 scaffolded for a
# model with 29 indexes (test/Fixtures/ComplexIndexes5xSqlServer/ScaffoldedIndexes), copied as they
# are, under the model declared here with SchemaKit (#419). The packed package has to read 5.x's
# annotations out of the snapshot (#380): without its readers the first diff is refused. The
# database 5.x's migration builds is held to the one 5.x's own script builds and to the one the
# model declared here creates, index by index from sys.indexes. 5.x had no SQL generator on SQL
# Server, so the migration is EF Core's own operations and needs no rewriter.
echo "==> A project that comes from EFCore.ComplexIndexes.SqlServer 5.x"
legacy=$work/LegacyIndexes
legacy_fixture=$root/test/Fixtures/ComplexIndexes5xSqlServer/ScaffoldedIndexes
legacy_snapshot=$legacy/Migrations/IndexesContextModelSnapshot.cs
mkdir -p "$legacy/Migrations"
cp "$legacy_fixture"/*.cs "$legacy/Migrations/"
build "$legacy"
use_db legacy

ef "$legacy" migrations has-pending-model-changes
if [[ $code == 0 ]] && has "$log" 'No changes have been made'; then
  ok "5.x: has-pending-model-changes on 5.x's snapshot" "no changes: the declarations are the indexes 5.x created"
else
  fail "5.x: has-pending-model-changes on 5.x's snapshot" "exit $code"
fi

ef "$legacy" migrations add Moved
if [[ $code == 0 ]] && empty "$(migration "$legacy/Migrations" Moved)" && has "$legacy_snapshot" 'CodoMetis:SqlServer.Index' \
    && lacks "$legacy_snapshot" 'CustomIndex:'; then
  ok "5.x: migrations add" "an empty migration; the snapshot now holds SchemaKit's declarations"
else
  fail "5.x: migrations add" "the first migration after the move is not empty"
fi
build "$legacy"
ef "$legacy" migrations remove
# EF Core writes the snapshot back from the target model of 5.x's migration: 5.x's annotations again.
if [[ $code == 0 && -z $(migration "$legacy/Migrations" Moved) ]] && has "$legacy_snapshot" 'CustomIndex:CompositeIndexes' 'CustomIndex:IsIndexed' \
    && lacks "$legacy_snapshot" 'CodoMetis:SqlServer.Index'; then
  ok "5.x: migrations remove" "the migration is gone, the snapshot holds 5.x's annotations again"
else
  fail "5.x: migrations remove" "exit $code"
fi
build "$legacy"
ef "$legacy" migrations add Moved
if [[ $code == 0 ]] && empty "$(migration "$legacy/Migrations" Moved)"; then
  ok "5.x: migrations add after the remove" "empty again: the snapshot the remove wrote back is read"
else
  fail "5.x: migrations add after the remove" "the migration is not empty"
fi
build "$legacy"

# The three databases: 5.x's migration and the empty one after it, applied through the packed
# package; 5.x's own script; and EnsureCreated() of the model declared here.
legacy_indexes() { grep -E '^(INDEX|KEY) ' "$log" > "$work/$1.indexes"; }
ef "$legacy" database update
[[ $code == 0 ]] || fail "5.x: database update" "exit $code: 5.x's migration did not apply"
judge check "$(db legacy)" legacy
legacy_indexes legacy
legacy_check=$log
judge apply "$(db legacy_5x)" "$legacy_fixture/Initial.sql" 1
[[ $code == 0 ]] || fail "5.x: the script 5.x's migration was written as" "the script does not run"
judge check "$(db legacy_5x)" legacy
legacy_indexes legacy_5x
use_db legacy_created
in_dir "$legacy" legacy-ensure-created dotnet bin/Debug/net11.0/LegacyIndexes.dll ensure-created
[[ $code == 0 ]] || fail "5.x: EnsureCreated() of the model declared here" "exit $code"
judge check "$(db legacy_created)" legacy
legacy_indexes legacy_created
log=$legacy_check
if [[ $(grep -c '^INDEX ' "$work/legacy.indexes") == 29 ]] && cmp -s "$work/legacy.indexes" "$work/legacy_5x.indexes" \
    && cmp -s "$work/legacy.indexes" "$work/legacy_created.indexes" \
    && has "$log" 'INDEX dbo.accounts ux_account_nick: NONCLUSTERED UNIQUE (Nick) WHERE ([Nick] IS NOT NULL)' \
      'INDEX fin.ledgers cx_ledger: CLUSTERED UNIQUE (BookedAt, Number DESC) FILLFACTOR 90 COMPRESSION PAGE' \
      'INDEX dbo.members IX_members_Handle: NONCLUSTERED UNIQUE (Handle) WHERE ([LeftOn] IS NULL)' \
      'MEMBER: accepted' 'MEMBER-AGAIN: Msg 2601 IX_members_Handle' 'MEMBER-LEFT-AGAIN: accepted' \
      'NO-NICK: accepted' 'NO-NICK-AGAIN: accepted' 'NICK: accepted' 'NICK-AGAIN: Msg 2601 ux_account_nick'; then
  ok "5.x: database update, 5.x's migration as scaffolded" "the 29 indexes in sys.indexes, as 5.x's script and EnsureCreated() build them; a second handle and nick are refused (Msg 2601), a handle of a member who left and two accounts without a nick are not"
else
  diff "$work/legacy.indexes" "$work/legacy_5x.indexes" >> "$log"
  diff "$work/legacy.indexes" "$work/legacy_created.indexes" >> "$log"
  fail "5.x: database update, 5.x's migration as scaffolded" "the database does not hold the 29 indexes 5.x's script and the model build, or does not enforce them"
fi

use_db legacy
ef "$legacy" database update 0
judge check "$(db legacy)" legacy
if [[ $code == 0 ]] && has "$log" 'INDEXES: none' 'TABLE: members missing'; then
  ok "5.x: database update 0" "the way back: the tables are gone"
else
  fail "5.x: database update 0" "the Down of 5.x's migration did not apply"
fi

# ---- the outcome ------------------------------------------------------------------------------------------------

echo
echo "Every path behaved as expected ($(( SECONDS - started )) s)."
