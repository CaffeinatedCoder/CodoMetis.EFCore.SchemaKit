#!/usr/bin/env bash
# Runs the probes of spike H on the three servers SPIKE_H_PG16, SPIKE_H_PG18 and SPIKE_H_MSSQL name:
#   spikes/H.UncoveredGroups/run.sh          every group
#   spikes/H.UncoveredGroups/run.sh 1 4 17   these
set -euo pipefail
cd "$(dirname "$0")"
: "${SPIKE_H_PG16:?an Npgsql connection string}" "${SPIKE_H_PG18:?an Npgsql connection string}" "${SPIKE_H_MSSQL:?a SqlClient connection string}"
exec dotnet run -c Release -v q -- "$@"
