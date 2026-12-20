# DinoTame auf Proxmox

## Paket auf dem Windows-Entwicklungsrechner erstellen

Im Ordner `v2` mit PowerShell 7 und .NET 10 SDK `./Publish-Deployment.ps1` ausführen. Im ausgegebenen Ordner liegen das Archiv `dinotame-linux.tar.gz`, diese Anleitung und der Ordner `admin` für Windows. Jedes Paket erhält einen eigenen Ordner.

## Server installieren

1. In Proxmox eine eigene Debian-13-VM (amd64) anlegen und für den Start beim Booten des Hosts konfigurieren. Als Startwerte eignen sich 2 vCPU, 2 GiB RAM und 20 GiB SSD. Der Installer gehört ausschließlich in die VM. Die Ersteinrichtung startet mit leerer Datenbank und deaktiviertem Twitch.
2. Der VM und dem Admin-PC feste IPv4-Adressen im privaten Netz geben. Die Beispiele verwenden 192.168.10.20 für die VM und 192.168.10.30 für Windows. In der VM-Firewall TCP 5443 nur von der Admin-IP erlauben, alle übrigen Quellen für diesen Port sperren. Den eigenen Wartungszugang erhalten. Keine Freigabe am Internetrouter. Für externen Zugriff ein privates VPN mit fester Quell-IP verwenden. Die App prüft die tatsächliche Quelladresse ohne Proxy-Header.
3. In der VM als root [Microsofts Debian-Anleitung](https://learn.microsoft.com/de-de/dotnet/core/install/linux-debian) für das Paketarchiv befolgen. Mit `apt install aspnetcore-runtime-10.0 openssl` die Laufzeit und OpenSSL installieren. Systemzeit prüfen.
4. Das Linux-Archiv über einen vertrauenswürdigen Weg in einen neuen, nur für root zugänglichen Ordner der VM übertragen. Dort als root starten. Die Beispieladressen durch die eigenen ersetzen.

```bash
tar -xzf dinotame-linux.tar.gz
bash install.sh 192.168.10.20 192.168.10.30
systemctl status dinotame
journalctl -u dinotame -n 40 --no-pager
ss -ltn | grep -E ':(5178|5443) '
```

Erwartet werden HTTP nur auf 127.0.0.1:5178 und HTTPS auf der VM-Adresse an Port 5443. Der Netzwerkzugang akzeptiert nur den Admin-Schlüssel. Der Streamer.bot-Import bleibt auf diesem Zugang gesperrt. Die getrennte Anbindung des Streamer.bot-PCs folgt beim Abschlusstest.

## Admin-PC verbinden

Den Ordner `admin` vollständig auf den Windows-PC kopieren und die .NET 10 Desktop Runtime installieren. Für den normalen Betrieb genügt ein Doppelklick auf `DinoTame.Admin.exe`. Den SHA-256-Fingerabdruck direkt über die vertrauenswürdige VM-Konsole prüfen. Den Admin-Schlüssel dort als root aus `/etc/dinotame/server.env` auslesen und in einem Passwortmanager sichern. Keine Zugangsdaten in Chat, Screenshots oder Befehlszeilen übernehmen.

```bash
openssl x509 -in /etc/dinotame/server.crt -noout -enddate -fingerprint -sha256
```

1. Im Fenster „Serververbindung“ die IPv4-Adresse der VM und den Fingerabdruck hinter dem Gleichheitszeichen eingeben. Doppelpunkte sind zulässig.
2. Den Admin-Schlüssel eingeben und „Verbindung testen“ wählen. Der Test lädt die Servereinstellungen ohne Änderungen.
3. Optional „Anmeldedaten für dieses Windows-Konto speichern“ ankreuzen und „Verbinden“ wählen. Erst nach erfolgreicher Prüfung speichert Windows die Verbindung im Anmeldeinformationsmanager unter `DinoTame.v2/Admin`. Auf gemeinsam genutzten Konten die Option deaktiviert lassen.
4. Bei gespeicherter Anmeldung öffnet der nächste Start direkt das Dashboard. Unter „Einstellungen“ die Verbindung testen, ändern oder den Windows-Eintrag löschen. Das Löschen beendet die aktuelle Sitzung nicht. Bei geänderter IP oder geändertem Zertifikat ist der Schlüssel erneut erforderlich.

Für eine reine Layoutansicht gibt es „Lokale Vorschau“. Der bisherige PowerShell-Starter bleibt optional und verwendet seine eigenen Sitzungsdaten.

Im Fenstertitel die Ziel-IP prüfen. Alle WPF-Clients prüfen Zertifikat-Fingerabdruck, Gültigkeitszeitraum und Server-IP. Ein globaler Vertrauenseintrag in Windows ist unnötig. Bei einem Fehler gibt es keinen automatischen Wechsel auf HTTP. Das Schließen der Administration lässt den Server weiterlaufen.

## Wartung

- Die Dateien in `/opt/dinotame` gehören root. Der Dienst läuft als `dinotame`. Einstellungen in `/etc/dinotame/server.env` bleiben bei Updates erhalten. Nach Änderungen `systemctl restart dinotame` ausführen. Für Twitch erst beim Abschlusstest `DINOTAME_TWITCH_ENABLED=1` setzen und über das WPF-Chatfenster anmelden.
- `/var/lib/dinotame` enthält SQLite, automatische Backups, Twitch-Zugangsdaten und den Data-Protection-Schlüsselbund im Dienstprofil. Unter Linux kann dieser Schlüsselbund unverschlüsselt auf dem Datenträger liegen. VM-Datenträger und externe Sicherungen schützen. Für eine vollständige Sicherung den Dienst stoppen, `/etc/dinotame` und `/var/lib/dinotame` mit Eigentümern und Rechten verschlüsselt extern sichern, anschließend wieder starten. SQLite-Backups alleine enthalten keine Anmeldung.
- Das Zertifikat gilt 365 Tage. Vor Ablauf oder bei neuer VM-IP mit dem OpenSSL-Befehl aus `install.sh` ein neues Paar in einem privaten Arbeitsordner erzeugen, die IP im SAN anpassen und beide Dateien mit `install -o root -g dinotame -m 0640` nach `/etc/dinotame/` übernehmen. Bind-Adresse und Firewall prüfen, Dienst neu starten und Fingerabdruck erneut über die VM-Konsole abgleichen. Bei Wechsel des Admin-PCs `DINOTAME_ADMIN_PC` und Firewall anpassen. Zum Schlüsselwechsel in der Konsole mit `openssl rand -hex 32` einen neuen Wert für `DINOTAME_ADMIN_KEY` erzeugen.
- Update nach externer Sicherung aus einem frisch entpackten Paket mit `bash install.sh` ohne Parameter ausführen. Zuvor den alten Pfad mit `readlink -f /opt/dinotame/current` festhalten. Der Installer schaltet den Symlink um und startet den Dienst neu. Passende Windows-App übernehmen. Bei Fehlern Dienst stoppen, vorherige Version und zugehörige Sicherung inklusive passender Datenbank und Dienstdatei wiederherstellen, `systemctl daemon-reload` und `systemctl start dinotame` ausführen.

## Abnahme

VM neu starten, Dienststatus und Listener prüfen, Dashboard laden und eine Einstellung speichern und zurücksetzen. Von einem anderen PC die Netzsperre prüfen. Eine Sicherung auf einer isolierten Test-VM wiederherstellen. Erst danach Twitch und Streamer.bot im Zielaufbau testen.

Der lokale HTTPS-Test benötigt freie Ports 5178 und 5443. Aus `v2` nach dem Release-Build ausführen.

```powershell
dotnet run -c Release --no-build --project DinoTame.Tests -- --https DinoTame.Server/bin/Release/net10.0/DinoTame.Server.dll
```

Für den optionalen separaten Zuschauer-Dienst siehe [Viewer.md](Viewer.md).
