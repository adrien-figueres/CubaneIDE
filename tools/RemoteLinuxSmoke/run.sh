#!/bin/bash
# Installe réellement le paquet Linux dans un conteneur jetable qui a son propre systemd et son propre Docker.
# Rien n'est installé sur la machine : conteneur et image d'essai sont supprimés à la fin.
# Usage : bash tools/RemoteLinuxSmoke/run.sh dist/remote/cubane-cloud-<version>-linux-x64.tar.gz
set -euo pipefail
export MSYS_NO_PATHCONV=1
archive="$1"
name="cubane-remote-smoke-$$"
trap 'docker rm -f -v "$name" >/dev/null 2>&1 || true; docker image rm cubane-remote-smoke >/dev/null 2>&1 || true' EXIT

docker build -q -t cubane-remote-smoke - >/dev/null <<'E'
FROM ubuntu:24.04
RUN apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq systemd curl ca-certificates iproute2 docker.io docker-compose-v2 >/dev/null
CMD ["/lib/systemd/systemd"]
E
docker run -d --name "$name" --privileged --tmpfs /run --tmpfs /tmp -v /var/lib/docker -v /var/lib/containerd cubane-remote-smoke >/dev/null
docker cp "$archive" "$name:/root/paquet.tar.gz" >/dev/null
docker cp "$(dirname "$0")/inside.sh" "$name:/root/inside.sh" >/dev/null
sleep 5
docker exec "$name" bash /root/inside.sh
