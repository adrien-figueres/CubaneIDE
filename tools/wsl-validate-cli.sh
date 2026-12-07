#!/usr/bin/env bash
# Validation réelle des méthodes d'installation du catalogue des CLI (ADR 0010), sous Linux (WSL de test).
# Installe pour l'utilisateur, sans sudo :
#   - Node.js LTS (archive officielle, empreinte SHA-256 vérifiée) dans ~/.cache/cubane-validation/node ;
#   - uv (archive officielle, empreinte vérifiée) dans ~/.cache/cubane-validation/bin ;
#   - pipx via uv, avec un Python géré par uv.
# Puis lance le test opt-in « CliInstallValidation » : installation d'une version précédente → détection → recherche de
# mise à jour → mise à jour → nouvelle détection, avec le code de Cubane.Core. Les CLI installées restent dans le profil
# WSL (désinstallation : npm uninstall -g …, uv tool uninstall …, pipx uninstall …, puis supprimer ~/.cache/cubane-validation).
#
# Usage (depuis Windows) :
#   wsl -d Ubuntu-24.04 -- bash tools/wsl-validate-cli.sh [ids]      ids : ex. « codex:npm,aider:uv » (défaut : toutes)
set -euo pipefail

src="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
root="$HOME/.cache/cubane-validation"
mkdir -p "$root/bin" "$root/dl"
cd "$root/dl"

# PATH propre : sans les dossiers Windows (/mnt/c/…) que WSL ajoute, pour ne mesurer que les installations Linux.
clean_path="$(echo "$PATH" | tr ':' '\n' | grep -v '^/mnt/' | paste -sd: -)"
export PATH="$root/node/bin:$root/bin:$HOME/.local/bin:$clean_path"

if [ ! -x "$root/node/bin/node" ]; then
    version="$(curl -fsSL https://nodejs.org/dist/index.json | python3 -c 'import json,sys; print(next(r["version"] for r in json.load(sys.stdin) if r["lts"]))')"
    file="node-$version-linux-x64.tar.xz"
    curl -fsSLO "https://nodejs.org/dist/$version/$file"
    curl -fsSL "https://nodejs.org/dist/$version/SHASUMS256.txt" | grep " $file\$" | sha256sum -c -
    rm -rf "$root/node" && mkdir -p "$root/node"
    tar -xJf "$file" -C "$root/node" --strip-components=1
fi

if [ ! -x "$root/bin/uv" ]; then
    file="uv-x86_64-unknown-linux-gnu.tar.gz"
    curl -fsSLO "https://github.com/astral-sh/uv/releases/latest/download/$file"
    curl -fsSLO "https://github.com/astral-sh/uv/releases/latest/download/$file.sha256"
    sha256sum -c "$file.sha256"
    tar -xzf "$file" --strip-components=1 -C "$root/bin"
fi

# Le Node.js officiel dépend de libatomic1, absent d'une Ubuntu minimale : copie utilisateur du paquet Ubuntu, sans sudo.
if ! node --version >/dev/null 2>&1; then
    mkdir -p "$root/libatomic" && (cd "$root/libatomic" && apt-get download libatomic1 && dpkg-deb -x libatomic1_*.deb .)
fi
export LD_LIBRARY_PATH="$root/libatomic/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"

if ! command -v pipx >/dev/null; then
    uv tool install pipx --python-preference only-managed
fi

echo "node $(node --version) · npm $(npm --version) · $(uv --version) · pipx $(pipx --version)"
echo "préfixe npm : $(npm config get prefix)"

export DOTNET_ROOT="$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export PATH="$PATH:$DOTNET_ROOT"
export CUBANE_VALIDATE_CLI=1
export CUBANE_VALIDATE_CLI_IDS="${1:-}"
export CUBANE_VALIDATION_REPORT="$root/rapport.md"
CUBANE_CONFIG_DIR="$(mktemp -d)"
export CUBANE_CONFIG_DIR

work="$HOME/.cache/cubane-wsl/work"
mkdir -p "$work"
exec 9>"$HOME/.cache/cubane-wsl/lock"
flock 9
rsync -a --delete --exclude 'bin/' --exclude 'obj/' --exclude '.vs/' --exclude 'dist/' "$src/" "$work/"
cd "$work"
status=0
dotnet test tests/Cubane.Core.Tests --nologo --verbosity quiet --filter "FullyQualifiedName~CliInstallValidation" \
    --logger "console;verbosity=normal" || status=$?
echo "---- rapport ($CUBANE_VALIDATION_REPORT) ----"
cat "$CUBANE_VALIDATION_REPORT" 2>/dev/null || true
exit $status
