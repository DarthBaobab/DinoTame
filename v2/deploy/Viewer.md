# DinoTame Viewer für Henne

## Gaming-PC

In v2 mit PowerShell 7 und .NET 10 SDK ./Publish-Deployment.ps1 ausführen. Beide tar.gz-Dateien aus dem ausgegebenen Ordner privat zur VM übertragen. Windows-Admin wie in README.md aktualisieren. In der Twitch Developer Console eine eigene vertrauliche Website-App mit exakt https://dinotame.darthbaobab.de/auth/twitch/callback registrieren. Die Bot-App bleibt unverändert. Zugangsdaten im Passwortmanager halten. Die Viewer-App fordert nur openid an und speichert keine Twitch-Tokens.

## Debian amd64 als root

Wartungsfenster wählen. Vor jedem Update dinotame stoppen und /etc/dinotame, /var/lib/dinotame und gegebenenfalls /var/lib/dinotame-viewer mit Rechten verschlüsselt extern sichern. Bisherige Ziele von /opt/dinotame/current und /opt/dinotame-viewer/current mit readlink -f festhalten. ASP.NET Core Runtime 10 verwenden.

Beide Archive in einen neuen privaten Ordner entpacken. Beim ersten Mal folgende Schritte ausführen.

    tar xzf dinotame-linux.tar.gz
    tar xzf dinotame-viewer-linux-x64.tar.gz
    useradd --system --user-group --home-dir /var/lib/dinotame-viewer --shell /usr/sbin/nologin dinotame-viewer
    install -m 0600 viewer.env.example /etc/dinotame/viewer.env

In der privaten VM-Konsole mit openssl rand -hex 32 einen neuen unabhängigen Schlüssel erzeugen. DINOTAME_VIEWER_KEY in server.env und viewer.env unter /etc/dinotame identisch setzen. Nur in viewer.env TWITCH_VIEWER_CLIENT_ID und TWITCH_VIEWER_CLIENT_SECRET ergänzen. Keine Admin- oder Bot-Schlüssel übernehmen. Die Vorlage bei Updates nicht erneut installieren.

Bei Installation und Update nach dem Entpacken zuerst den bestehenden Server aktualisieren und Adminverbindung prüfen. Dann den Viewer übernehmen.

    bash install.sh
    systemctl is-active dinotame
    install -d /opt/dinotame-viewer
    release=$(mktemp -d /opt/dinotame-viewer/release.XXXXXXXX)
    cp -R viewer/. "$release/"
    chown -R root:root "$release"
    chmod -R u=rwX,go=rX "$release"
    ln -sfnT "$release" /opt/dinotame-viewer/current
    install -m 0644 dinotame-viewer.service /etc/systemd/system/
    systemctl daemon-reload
    systemctl enable dinotame-viewer
    systemctl restart dinotame-viewer
    systemctl status dinotame-viewer
    curl -i -H 'Host: dinotame.darthbaobab.de' http://127.0.0.1:5180/
    curl -i -H 'Host: dinotame.darthbaobab.de' http://127.0.0.1:5180/api/me

Erwartet werden 200 mit HTML und 401 mit JSON, jeweils private, no-store. Nach Konfigurationsänderungen betroffenen Dienst neu starten. Die Schlüssel in /var/lib/dinotame-viewer bleiben bei Updates bestehen. Nur systemd liest viewer.env. Der Prozess hat keinen Zugriff auf die Serverdateien.

## Gemeinsame Freigabe erst nach lokaler Abnahme

Vorher Herkunft und Web-Nutzungsrechte der mitgelieferten Dino-Icons klären. Schriftlizenzen liegen in wwwroot/design. Standort des bestehenden cloudflared prüfen. Nur bei gleichem Host dinotame.darthbaobab.de im vorhandenen Tunnel an http://127.0.0.1:5180 anbinden, Host erhalten, HTTPS erzwingen, Cache für den Host umgehen und Callback-Querys aus Logs ausschließen. Kein neuer Tunnel, keine Routeröffnung. 5178 und 5443 bleiben privat. Twitch-Login, Abbruch, Logout, Kontowechsel, Cache-Header und eigene Werte gegen Admin prüfen. Chatbefehle nur kopieren.

Rückbau durch Entfernen der Viewer-Route, systemctl disable --now dinotame-viewer, Entfernen von DINOTAME_VIEWER_KEY aus server.env und systemctl restart dinotame. Für einen reinen Versionswechsel den zuvor notierten Viewer-Pfad mit ln -sfnT wieder als current setzen und Dienst neu starten. Server-Rollback nach README.md inklusive passender Sicherung.
