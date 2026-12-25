#!/bin/bash
# Exécuté dans le conteneur d'essai par run.sh.
set -uo pipefail
cd /root && tar -xzf paquet.tar.gz && cd cubane-cloud-*/
password='un mot de passe long'
fail() { echo "ÉCHEC : $*"; journalctl -u cubane-remote --no-pager -n 30 2>/dev/null; docker logs cubane-remote-cubane-remote-1 2>&1 | tail -20; exit 1; }
code() { curl -sk -o /dev/null -w '%{http_code}' "$@"; }

# Vérifie un serveur installé : $1 adresse de base
check() {
    local base="$1" ip
    ip=$(hostname -I | awk '{print $1}')
    [ "$(code "$base/")" = 200 ] || fail "page"
    [ "$(code "$base/api/devices")" = 401 ] || fail "lecture sans connexion"
    [ "$(code -H 'Host: pirate.example' "$base/health")" = 400 ] || fail "hôte inconnu"
    local json='Content-Type: application/json' token
    [ "$(code -X POST -H "Origin: $base" -H "$json" -d '{"user":"admin","password":"faux"}' "$base/api/login")" = 403 ] || fail "mauvais mot de passe"
    [ "$(code -X POST -H "Origin: $base" -H "$json" -d '{"user":"intrus","password":"un autre mot de passe"}' "$base/api/setup")" = 409 ] || fail "premier compte déjà créé"
    [ "$(code -c /tmp/jar -X POST -H "Origin: $base" -H "$json" -d "{\"user\":\"admin\",\"password\":\"$password\",\"remember\":true}" "$base/api/login")" = 204 ] || fail "connexion"
    [ "$(code -b /tmp/jar -X POST -H 'Origin: https://pirate.example' -H "$json" -d '{"name":"x","password":"un autre mot de passe"}' "$base/api/admin/users")" = 403 ] || fail "origine étrangère"
    # Écriture des données par le compte du serveur : appairage, puis retrait.
    token=$(curl -sk -X POST -H "$json" -d "{\"user\":\"admin\",\"password\":\"$password\",\"device\":\"Essai\"}" "$base/api/pair" | sed 's/.*"token":"\([^"]*\)".*/\1/')
    curl -sk -b /tmp/jar "$base/api/devices" | grep -q '"name":"Essai"' || fail "appairage"
    [ "$(code -X DELETE -H "Authorization: Bearer $token" "$base/api/link")" = 204 ] || fail "retrait de l'appareil"
    # Accès réseau : l'adresse IP répond en HTTPS, jamais en mode local.
    if [[ "$base" == https* ]]; then [ "$(code "https://$ip:8765/health")" = 200 ] || fail "accès réseau"
    else [ "$(code "http://$ip:8765/health")" = 000 ] || fail "accès réseau non voulu"; fi
    [ "$(stat -c '%a %U' /var/lib/cubane-remote/remote.json)" = "600 cubane-cloud" ] || fail "droits de la configuration"
    [ "$(stat -c '%a %U' /var/lib/cubane-remote/keys)" = "700 cubane-cloud" ] || fail "droits des comptes"
}

for mode in service docker; do
    echo "== $mode, réseau"
    CUBANE_CLOUD_PASSWORD="$password" sh install.sh setup --yes --mode $mode --access network || fail "installation $mode"
    check https://127.0.0.1:8765
    if [ $mode = service ]; then
        systemctl is-enabled -q cubane-remote || fail "démarrage automatique"
        systemd-analyze security cubane-remote --no-pager | tail -1
    fi

    echo "== $mode, passage de nuit"
    systemctl is-enabled -q cubane-cloud-update.timer || fail "minuterie"
    systemd-analyze verify /etc/systemd/system/cubane-cloud-update.timer || fail "minuterie invalide"
    # Sans version publique plus récente, ou sans réponse de GitHub, le serveur en place ne bouge pas.
    systemctl start cubane-cloud-update.service; journalctl -u cubane-cloud-update.service --no-pager -n 6 -o cat
    [ "$(stat -c '%a' /var/lib/cubane-remote/update.json)" = 644 ] || fail "compte rendu lisible par le serveur"
    check https://127.0.0.1:8765

    echo "== $mode, mise à jour vers l'accès local, mot de passe conservé"
    sh install.sh setup --yes --access local || fail "mise à jour $mode"
    check http://127.0.0.1:8765
    sh install.sh status || fail "état"
    sh install.sh setup --yes --auto-update off || fail "réglage $mode"
    [ ! -e /etc/systemd/system/cubane-cloud-update.timer ] || fail "minuterie restante"
    sh install.sh setup --yes --auto-update on || fail "réglage $mode"
    systemctl is-enabled -q cubane-cloud-update.timer || fail "minuterie rétablie"

    if [ $mode = docker ]; then
        echo "== docker, mise à jour ratée : la version précédente doit revenir"
        mv docker/app/Cubane.Cloud.dll /tmp/
        sh install.sh setup --yes && fail "la mise à jour aurait dû échouer"
        mv /tmp/Cubane.Cloud.dll docker/app/
        for _ in $(seq 20); do [ "$(code http://127.0.0.1:8765/health)" = 200 ] && break; sleep 1; done
        check http://127.0.0.1:8765
    fi

    echo "== $mode, désinstallation"
    sh install.sh uninstall --yes --purge || fail "désinstallation $mode"
    [ "$(code http://127.0.0.1:8765/health)" = 000 ] || fail "serveur encore actif"
    [ ! -e /opt/cubane-remote ] && [ ! -e /var/lib/cubane-remote ] && [ ! -e /etc/systemd/system/cubane-remote.service ] && [ ! -e /etc/systemd/system/cubane-cloud-update.timer ] || fail "restes"
    ! id cubane-cloud >/dev/null 2>&1 || fail "compte système restant"
    [ "$(docker ps -aq | wc -l)" = 0 ] || fail "conteneur restant"
done
echo "OK : service et Docker, réseau et local, mise à jour, retour arrière, désinstallation."
