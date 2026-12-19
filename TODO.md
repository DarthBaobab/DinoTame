# DinoTame 2.0 – Aufgaben

## Administration und Datengrundlage

- [x] WPF-Direktstart mit Serververbindung, HTTPS-Test und optionaler Speicherung im Windows-Anmeldeinformationsmanager.

- [x] Automatische und manuelle SQLite-Backups, Upgrade-Sicherungen, Integritätsprüfung und getestete Wiederherstellung.
- [x] Transaktionales Spielprotokoll mit Kategorie, Textsuche und Seitenwechsel in WPF.

- [x] Balancing-Profile lokal bearbeiten, vergleichen, speichern, löschen und als versionierte JSON-Dateien übertragen.
- [x] Spiel- und Chatregeln gemeinsam mit Revisionsschutz aktivieren und den vorherigen Stand zur Wiederherstellung bereithalten.

- [x] WPF-Dashboard mit Bestandszahlen, Teilnehmern, Countdowns, Duellstatus, Bossprognose und manueller Eventsteuerung.
- [ ] Beim Abschlusstest Dashboard und Chatankündigungen im tatsächlichen Twitch-Aufbau prüfen.

- [x] Spielregeln mit lokaler API, SQLite-Speicherung und Revisionsschutz.
- [x] WPF-Spielregeln nach Spielbereichen gliedern, Eingabegrenzen und Fehler anzeigen.
- [x] Vorschauen und Anzeige ungespeicherter Änderungen; Rückfrage vor dem Verwerfen.
- [x] Spieler über stabile Twitch-IDs sowie Dino-Sammlungen und Ressourcen in SQLite speichern.
- [x] Bestehende v2-Einstellungen ohne Datenverlust auf das erweiterte Schema migrieren.
- [x] Speicherung, ungültige Eingaben, Besitzerzuordnung, Rollback und konkurrierende Änderungen testen.
- [x] Spieler-API: Spieler suchen, Spielerstand und Sammlung abrufen; kontrollierte Änderungen mit Revision.
- [x] HTTP-Tests für Zugriffsschutz, Pflichtfelder, Suche, paralleles Speichern, fremde Dino-IDs und Persistenz nach Neustart.
- [x] WPF-Spielerverwaltung: Suche mit Ergebnisseiten, Spielerübersicht, Dino-Sammlung und Ressourcenansicht.
- [x] Namen und Ressourcen in WPF bearbeiten; Sammlung und externe Zuschauerzeit erhalten; ungespeicherte Eingaben und Revisionskonflikte berücksichtigen.
- [x] Spieler direkt in der WPF-Administration mit Twitch-ID, Login und Anzeigename anlegen.

## Streamer.bot und Twitch

- [x] Watchtime-Quelle ermitteln: **Auto Add Watchtime**, persistierte Twitch-Variable **`watchtime` in Sekunden**. Eierpaste-Zähler getrennt halten.
- [x] Streamer.bot-Skript und Empfangs-API mit getrenntem Schlüssel, persistierter Lieferung, Wiederholungs- und Rücksetzungsbehandlung implementieren.
- [x] Neue Live-Minuten einschließlich Sekundenresten ableiten und Regeneration atomar anwenden. Kein eigener Zuschauerzeit-Zähler in DinoTame.
- [x] Skript gegen lokale Streamer.bot-1.0.7-Schnittstellen kompilieren; Wiederholungen, Antwortverlust, Regeneration, Migration und HTTP-Neustarts testen.
- [x] Serveradresse in der Streamer.bot-Bridge konfigurierbar machen; entfernten Zugriff per HTTPS und lokale Tunnel berücksichtigen.
- [ ] **Erst am Ende:** HTTPS-Zugang/Tunnel einrichten und den gemeinsamen Verbindungstest mit dem getrennten Streamer.bot-PC durchführen ([Plan](v2/StreamerBot/README.md)).
- [x] Pro 60 neue Live-Minuten standardmäßig 20 Eierpaste, konfigurierbar in WPF.
- [x] Befehlsbasis für Registrierung, Sammlung, Dino-Details, Ressourcen, Watchtime, Füttern und Hilfe implementieren.
- [x] Live-/Offline-Freigaben, Mindestrollen und Pausen je Befehl mit Revisionsschutz speichern.
- [x] Speichergrundlage für einen aktiven Verarbeiter je Kanal: erneuerbare Lease, Ablauf, Besitzerwechsel und Schutz vor Nachrichtenwiederholungen.
- [x] Vorschau-API ohne Spieländerungen und ohne Versand an Twitch ergänzen.
- [x] WPF-Einstellungen und Vorschau für Chatbefehle ergänzen; Eingaben, ungespeicherte Änderungen und Revisionskonflikte berücksichtigen.
- [ ] Beim Abschlusstest die WPF-Bedienung der Chatbefehle mit dem tatsächlichen Aufbau prüfen.
- [x] Twitch-Transport über EventSub/API anbinden; Identität/Rollen, Live-Status, Lease-Verlängerung, Wiederverbindung und begrenzten Chatversand integrieren.
- [x] Twitch-Verbindungsstatus in der lokalen API und WPF anzeigen; standardmäßig keine Verbindung aufbauen.
- [x] Twitch-Protokoll, API-Verhalten und Worker mit simulierten Verbindungen prüfen, einschließlich Antwortverlust und Lease-Freigabe.
- [x] Twitch-Geräteanmeldung in WPF und automatische Token-Erneuerung auf dem Server.
- [ ] **Erst am Ende:** Echte Twitch-Anmeldung, Berechtigungen, Versand und Wiederverbindung mit dem tatsächlichen Aufbau prüfen.

## Spiel und Betrieb

- [x] Zufälliger Live-Spawn alle 15–30 Minuten, 90 Sekunden Teilnahme und automatische Auswertung. Manuelle Steuerung als WPF-Option.
- [x] Gemeinsame Zähmrunden mit Kibble, Betäubung, Levelbonus und WPF-Befehlsverwaltung.
- [x] Gemeinsame Jagd und Zähmung mit Schadensanteilen, Torpor, letztem Treffer und Fleischverteilung gemäß [Projektplan](v2/Projektplan.txt), Abschnitt 4.
- [x] Jagdkosten und Fleischertrag in 20.000 Jagden je Variante abgestimmt.
- [x] Neustart ohne v1-Import. Einmalig 1.000 Eierpaste je neuer Twitch-ID und basic als Standard-Kibble.
- [x] Dinos und Eierpaste mit Bestätigung verschenken und ursprünglichen Zähmer speichern.
- [x] PvP-Duelle mit manueller und automatischer Auswahl, XP und Verletzungen.
- [x] PvP-Arena mit Einsatz, Countdown, automatischer Auswertung und XP.
- [x] Gemeinsamer Live-Timer für Bosskampf und Arena, 45 Kataloggruppen, mehrere Dinos pro Spieler und stufenabhängige XP.
- [x] Favoriten, Namen, Aliase und bestätigtes Freilassen mehrerer Dinos.
- [x] Dauerhaftes Dossier mit Kartenfortschritt und sechs Erfolgen.
- [x] Zwölf Bossfähigkeiten mit WPF-Einstellungen, festen Krit-Chancen und reproduzierbaren Kampftests.
- [x] WPF-Kampfsimulator für zwei Teams mit gemeinsamer Bosskampflogik.
- [x] [Startwerte mit Rex-, Raptor- und gemischten Teams prüfen](v2/Chat/Bossvergleich.md). Referenzwerte vorerst beibehalten.
- [ ] Im Spieltest prüfen, ob der Vorteil bei zehn Spielern erwünscht ist (alle 45 Bossgruppen wurden simuliert).
- [x] Artspezifische Attributzuwächse aus Zusatzleveln berechnen und über !dino anzeigen.
- [ ] OBS und Viewer anbinden.
- [x] Proxmox-Betrieb und geschützten Zugriff vom Admin-PC vorbereiten ([Paket und Anleitung](v2/deploy/README.md)).
- [ ] Abschlusstest auf der Ziel-VM mit Autostart, Firewall, HTTPS vom Admin-PC und Wiederherstellung durchführen.
- [ ] Später öffentliche Spieleransicht mit Twitch-Login, Extension und Expeditionen prüfen.

Keine automatische Übernahme alter Sammlungen. Entwicklung und Tests verwenden eine eigene Datenbank; die laufende Stream-Installation bleibt getrennt.
