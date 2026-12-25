#!/bin/sh
# Installe CubaneCloud : service systemd ou conteneur Docker.
#   sudo sh install.sh                       assistant
#   sudo sh install.sh setup --yes …         sans questions (sh install.sh help pour les options)
#   sudo sh install.sh uninstall             désinstallation
set -eu
here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
# .NET s'arrête sans la bibliothèque ICU ; sans elle, seuls les tris accentués sont moins précis.
if ! { ldconfig -p 2>/dev/null || /sbin/ldconfig -p 2>/dev/null; } | grep -q libicuuc; then
    export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
fi
# L’archive est faite sous Windows, qui ne connaît pas ce droit.
chmod +x "$here/server/Cubane.Remote" 2>/dev/null || true
[ $# -gt 0 ] || set -- setup
exec "$here/server/Cubane.Remote" "$@"
