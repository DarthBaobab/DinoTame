# DinoTame 2.0

Auf dem Branch `v2` liegt die neue [Visual-Studio-Solution](v2/DinoTame.slnx) im Ordner `v2`. Die Dateien im Stammverzeichnis gehören zum bisherigen Streamer.bot-Projekt. Die neue Anwendung verwendet eine eigene, lokale Testdatenbank.

## Auf dem Windows-Entwicklungsrechner starten

Voraussetzungen sind ein .NET-10-SDK, Visual Studio mit .NET-10- und WPF-Unterstützung sowie PowerShell 7. Für eine frische Arbeitskopie in einem freien Ordner in PowerShell ausführen.

```powershell
git clone --branch v2 https://github.com/DarthBaobab/DinoTame.git DinoTame-v2
Set-Location DinoTame-v2
pwsh -NoProfile -File .\v2\Start-Local.ps1
```

Der Starter baut die Solution, prüft die Spielregeln und öffnet die Administration. Die lokale API lauscht auf 127.0.0.1, Port 5178. Bei jedem Start erzeugt der Starter einen temporären Schlüssel für beide Prozesse. Beim Schließen der Administration beendet er seinen Testserver. Die Einstellungen bleiben in `v2/data/dinotame.db`. Für die reine Layout-Vorschau kann man in Visual Studio `DinoTame.Admin` direkt starten. Zum Speichern wird der Server benötigt.

### Erster Funktionstest

1. Im WPF-Fenster den Wert für Referenzspieler von 5 auf 10 setzen. Bei zehn Spielern sollte die Vorschau von 160 auf 100 Prozent wechseln.
2. Speichern und neu laden. Die Revision muss beim Speichern steigen.
3. Das Fenster schließen und den Starter erneut aufrufen. Der Wert 10 muss erhalten bleiben.
4. Über „Standardwerte“ und „Speichern“ wieder die Ausgangswerte setzen.

## Stand der ersten Entwicklungsversion

- **Core** berechnet Bossleben nach eindeutigen Spielern. Bei fünf Referenzspielern erhöht jeder weitere Spieler das Leben um 12 Prozent des Grundwerts. Bis zu drei unterschiedliche Dinos je Spieler sind voreingestellt. Mehrere Dinos derselben Spezies sind möglich.
- **Regeneration** rechnet mit gutgeschriebenen Live-Minuten. Fleisch heilt lebende Dinos. Die automatische Erfassung der Zuschauerzeit folgt später.
- **Erfahrung** berücksichtigt XP-Übertrag, Levelgrenze und den Schutz bereits erreichter Level. Die Berechnung der individuellen Attributzuwächse steht aus.
- **Server** speichert derzeit die Regeln. Gleichzeitige Änderungen werden anhand der Revision erkannt. Bei Konflikten den Serverstand neu laden.
- **Admin** bietet neun editierbare Werte, Vorschau, Standardwerte, Speichern und Neuladen.
- **GitHub Actions** baut die Windows-Administration und den Linux-Server, prüft die Regeln und testet die SQLite-Speicherung einschließlich Serverneustart.

## Weitere Entwicklung

1. WPF-Bedienung prüfen, Eingabegrenzen verständlich anzeigen und die Einstellungen nach Spielbereichen gliedern.
2. Spieler, Sammlung, Eierpaste, Fleisch und Zuschauerzeit in SQLite verwalten. Keine automatische Übernahme alter Sammlungen.
3. Den Twitch-Chat über EventSub und die Twitch-API anbinden. Live- und Offline-Berechtigungen getrennt konfigurieren. Nur eine aktive Command-Verarbeitung pro Kanal zulassen.
4. Zähmung, Jagd, Schenken, PvP, Bossmechaniken mit festen Krit-Chancen und reproduzierbare Simulationen implementieren.
5. OBS, Viewer und optional Streamer.bot anbinden. Den dauerhaften Betrieb auf Proxmox und den geschützten Zugriff vom Admin-PC vorbereiten.
6. Später öffentliche Spieleransicht mit Twitch-Login, Extension und Expeditionen prüfen.

Der lokale Testserver ist für die Entwicklung auf einem Rechner vorgesehen. Keine Ports freigeben. Die laufende Stream-Installation und die Home-Assistant-VM werden beim Test nicht angesprochen.
