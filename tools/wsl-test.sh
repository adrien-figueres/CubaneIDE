#!/usr/bin/env bash
# Compile et teste le projet sous WSL, sans aucune fenêtre côté Windows.
# Le dépôt est copié dans ~/.cache/cubane-wsl/work (bin/obj restent sous Linux).
# Usage : tools/wsl-test.sh                 -> dotnet test
#         tools/wsl-test.sh dotnet build    -> autre commande
set -euo pipefail

src="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
base="$HOME/.cache/cubane-wsl"
work="$base/work"
mkdir -p "$work"

# Une seule exécution à la fois (plusieurs sessions peuvent lancer ce script).
exec 9>"$base/lock"
flock 9

rsync -a --delete --exclude 'bin/' --exclude 'obj/' --exclude '.vs/' --exclude 'dist/' "$src/" "$work/"

export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
CUBANE_CONFIG_DIR="$(mktemp -d)"
export CUBANE_CONFIG_DIR
trap 'rm -rf "$CUBANE_CONFIG_DIR"' EXIT

cd "$work"
if [ $# -eq 0 ]; then
    set -- dotnet test --nologo --verbosity quiet
fi
"$@"
