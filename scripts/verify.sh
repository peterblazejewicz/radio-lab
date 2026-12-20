#!/usr/bin/env bash
# SPDX-FileCopyrightText: The radio-lab contributors
# SPDX-License-Identifier: Apache-2.0
#
# Delivery gate: Release build, tests, REUSE lint. Stops at the first failing step.
# The Release build runs `dotnet format --verify-no-changes` per project before it compiles
# (Directory.Build.targets) and treats warnings as errors (Directory.Build.props).
set -eu

REUSE_VERSION=6.3.0   # exact pin; the charset-normalizer extra is the encoding module that reuse needs

cd "$(dirname "$0")/.."

if ! command -v uvx >/dev/null 2>&1; then
  echo "verify: uvx not found on PATH; install uv (https://docs.astral.sh/uv/) and run again" >&2
  exit 1
fi

step() {
  name=$1; shift
  if "$@"; then
    echo "verify: $name: ok"
  else
    echo "verify: $name: FAILED" >&2
    exit 1
  fi
}

step "build (Release, format verify, warnings as errors)" dotnet build LabRadio.slnx -c Release
step "test (Release)" dotnet test LabRadio.slnx -c Release --no-build
step "reuse lint" uvx --from "reuse[charset-normalizer]==$REUSE_VERSION" reuse lint
echo "verify: all steps passed"
