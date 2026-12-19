#!/bin/bash
set -euo pipefail
umask 077
cd "$(dirname "$0")"
[[ $EUID == 0 && -f server/DinoTame.Server.dll ]] || { echo "Als root aus dem entpackten Paket starten."; exit 1; }
/usr/bin/dotnet --list-runtimes | grep -q '^Microsoft.AspNetCore.App 10\.' || { echo "aspnetcore-runtime-10.0 fehlt"; exit 1; }
command -v openssl >/dev/null
config=/etc/dinotame
base=/opt/dinotame
if [[ ! -f $config/server.env ]]; then
    [[ $# == 2 ]] || { echo "Aufruf: bash install.sh SERVER_IPV4 ADMIN_PC_IPV4"; exit 1; }
    for ip in "$@"; do
        [[ $ip =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ && $ip != 0.0.0.0 ]] || exit 1
        for octet in ${ip//./ }; do
            [[ $octet == 0 || $octet != 0* ]] && (( 10#$octet < 256 )) || exit 1
        done
    done
    if ! id dinotame >/dev/null 2>&1; then
        useradd --system --user-group --home-dir /var/lib/dinotame --no-create-home --shell /usr/sbin/nologin dinotame
    fi
    install -d -m 0750 -g dinotame "$config"
    openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj "/CN=$1" \
        -addext "subjectAltName=IP:$1" -addext "extendedKeyUsage=serverAuth" -addext "basicConstraints=critical,CA:FALSE" \
        -keyout "$config/server.key" -out "$config/server.crt"
    chgrp dinotame "$config/server."{crt,key}
    chmod 0640 "$config/server."{crt,key}
    secret=$(openssl rand -hex 32)
    printf '%s\n' "DINOTAME_ADMIN_BIND=$1" "DINOTAME_ADMIN_PC=$2" "DINOTAME_TLS_DIR=$config" \
        "DINOTAME_ADMIN_KEY=$secret" "DINOTAME_TWITCH_ENABLED=0" > "$config/server.env.new"
    mv "$config/server.env.new" "$config/server.env"
elif [[ $# != 0 ]]; then
    echo "Bestehende Einstellungen bleiben erhalten. Update ohne Parameter aufrufen."
    exit 1
fi
install -d -m 0755 "$base"
release=$(mktemp -d "$base/release.XXXXXXXX")
cp -R server/. "$release/"
chown -R root:root "$release"
chmod -R u=rwX,go=rX "$release"
install -m 0644 dinotame.service /etc/systemd/system/dinotame.service
systemctl daemon-reload
systemctl stop dinotame.service
ln -s "$release" "$release.link"
mv -Tf "$release.link" "$base/current"
systemctl enable --now dinotame.service
sleep 3
openssl x509 -in "$config/server.crt" -noout -enddate -fingerprint -sha256
systemctl is-active dinotame.service
