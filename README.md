# DinoTame 2.0

Auf dem Branch `v2` liegt die neue [Visual-Studio-Solution](v2/DinoTame.slnx) im Ordner `v2`. Die Dateien im Stammverzeichnis gehören zum bisherigen Streamer.bot-Projekt. Die neue Anwendung verwendet eine eigene, lokale Testdatenbank.

## Auf dem Windows-Entwicklungsrechner starten

Voraussetzungen sind ein .NET-10-SDK, Visual Studio mit .NET-10- und WPF-Unterstützung sowie PowerShell 7. Für eine frische Arbeitskopie in einem freien Ordner in PowerShell ausführen.

```powershell
git clone --branch v2 https://github.com/DarthBaobab/DinoTame.git DinoTame-v2
Set-Location DinoTame-v2
pwsh -NoProfile -File .\v2\Start-Local.ps1
```

Für den [Betrieb mit einem eigenen Server](v2/deploy/README.md) genügt ein Doppelklick auf `DinoTame.Admin.exe`. Die Verbindung lässt sich direkt in der App einrichten und für das eigene Windows-Konto speichern.

Der Starter baut die Solution, prüft die Spielregeln und öffnet die Administration. Die lokale API lauscht auf 127.0.0.1, Port 5178. Bei jedem Start erzeugt der Starter einen temporären Schlüssel für beide Prozesse. Beim Schließen der Administration beendet er seinen Testserver. Die Einstellungen bleiben in `v2/data/dinotame.db`. Für die reine Layout-Vorschau kann man in Visual Studio `DinoTame.Admin` direkt starten. Zum Speichern wird der Server benötigt.

### Erster Funktionstest

1. Im WPF-Fenster den Wert für Referenzspieler von 5 auf 10 setzen. Bei zehn Spielern sollte die Vorschau von 160 auf 100 Prozent wechseln.
2. Speichern und neu laden. Die Revision muss beim Speichern steigen.
3. Das Fenster schließen und den Starter erneut aufrufen. Der Wert 10 muss erhalten bleiben.
4. Über „Standardwerte“ und „Speichern“ wieder die Ausgangswerte setzen.

### Bedienung der WPF-Administration

#### Protokoll und Backups

Unter „Protokoll & Backups“ zeigt die Administration Spielereignisse nach Eintragsnummer, neueste zuerst. „Suchen“ aktualisiert die Liste. Nach Login, Twitch-ID, Dino-ID, Spezies oder Text suchen und optional die Ereignisart auswählen. Die Zeiten erscheinen in der lokalen Zeitzone des Admin-PCs. Das Protokoll beginnt mit Schema 11. Historische Ereignisse werden nicht nachträglich erzeugt.

Unter „Backups“ stehen die geprüften Sicherungen mit Zeitpunkt, Typ, Dateiname und Größe. „Jetzt sichern“ erstellt eine zusätzliche Kopie auf dem Server. Die Standardablage ist `v2/data/backups` beim lokalen Starter. Der Server prüft beim Start und dann jede Minute, ob die nächste Sicherung fällig ist. Versäumte Intervalle werden mit einer einzigen aktuellen Kopie abgedeckt.

| Servervariable | Standard | Bedeutung |
|---|---|---|
| `DINOTAME_BACKUP_DIR` | `backups` im Datenverzeichnis | Eigenes Verzeichnis je Datenbank, möglichst auf einem separaten Datenträger |
| `DINOTAME_BACKUP_MINUTES` | 60 | Abstand in Minuten von 1 bis 10.080 |
| `DINOTAME_BACKUP_KEEP` | 48 | Aufbewahrte automatische Kopien von 1 bis 1.000 |

Vor der Migration einer vorhandenen älteren Datenbank erstellt der Server eine eigene Upgrade-Kopie. Schlägt sie fehl, beginnt das Upgrade nicht. Im laufenden Betrieb werden Fehler im Serverprotokoll und in der Backup-Übersicht gemeldet. Die Bereinigung betrifft nur automatisch benannte Sicherungen. Manuelle Sicherungen und Upgrade-Kopien bleiben erhalten. Ihr Speicherverbrauch und der des Ereignisprotokolls wachsen mit der Nutzung.

Die SQLite-Kopien enthalten Spielerdaten, Einstellungen, laufende Runden und gespeicherte Chatantworten. Sie sind unverschlüsselt. Zugriff auf den Ordner beschränken und regelmäßig zusätzliche Kopien außerhalb des Servers aufbewahren. Lokale Profil-Dateien und separate Schlüsseldateien sind nicht Bestandteil der Datenbank.

**Wiederherstellung**

1. Server und lokale Administration beenden. Den bisherigen Datenordner einschließlich möglicher SQLite-Begleitdateien unverändert sichern.
2. In einem neuen, leeren Datenverzeichnis eine Kopie der gewünschten fertigen `.db` als `dinotame.db` ablegen. Keine `.partial`-Dateien oder Begleitdateien des alten Stands übernehmen.
3. `DINOTAME_DATA` auf dieses Verzeichnis setzen. Zunächst ohne Twitch und Streamer.bot starten. Spielregeln, Protokoll und einige Spielerstände prüfen. Auch ein älterer Stand von Timern, offenen Aktionen und Watchtime-Empfangsnummern wird wiederhergestellt.
4. Erst nach der Prüfung die Integrationen wieder aktivieren. Bei Problemen den Server stoppen und zum bisherigen Datenverzeichnis zurückwechseln.

#### Balancing-Profile und JSON-Dateien

Unter „Profile“ die aktuellen Einstellungen, einen gültigen Spielregelentwurf, eine Vorlage oder ein lokales Profil auswählen. „Auswahl bearbeiten“ öffnet eine lokale Kopie mit Spielregeln, Kampfsimulator, Chatbefehlen und Fähigkeiten. „Zum Vergleich“ zeigt die Unterschiede zum geladenen Serverstand. Die Vorlagen verwenden die Standardwerte als Basis.

| Vorlage | Wirkung |
|---|---|
| Normalbetrieb | Standardwerte der aktuellen Version |
| Event | Doppelte Sieg-XP bei Duell, Arena und allen fünf Bossstufen einschließlich doppeltem Arena-Gegnerbonus |
| Training | Arena-Anmeldung und Pause jeweils 30 Sekunden, Jagd und Arena ohne Einsatz. Bei Aktivierung bleiben echte Konsequenzen wie Verletzungen und XP bestehen. |

„Speichern“ legt die Auswahl unter einem eigenen Namen im Windows-Benutzerprofil unter `%LOCALAPPDATA%\DinoTame\Profiles` ab. Ein anderer Name erzeugt eine Kopie. Nur ein gleichnamiges lokales Profil kann nach Bestätigung ersetzt werden. Vorlagen bleiben unverändert. „Exportieren“ schreibt die ausgewählte Konfiguration einschließlich aller Chatregeln in eine JSON-Datei. Der Import öffnet zunächst eine Vorschau. Die Datei enthält weder Zugangsdaten noch Kanalbindung, Revisionen, Spieler oder laufende Runden. Profilbearbeitung und Dateiaustausch sind auch ohne Server möglich.

„Profil übernehmen“ aktiviert die angezeigten Änderungen nach Bestätigung. Chatbefehle, Berechtigungen und manueller Zähmmodus bleiben erhalten, solange ihr gemeinsames Kontrollkästchen deaktiviert ist. Die Twitch-Kanal-ID bleibt immer erhalten. Bei einem Konflikt neu laden und die Unterschiede erneut prüfen. Aktive Kämpfe können geänderte Regeln bei der Auswertung verwenden.

Nach erfolgreichem Wechsel speichert die Administration den unmittelbar vorherigen Serverstand lokal als `previous.json`. Zum Zurückwechseln „Vorheriger Serverstand“ auswählen und bei Bedarf auch die Chatbefehle übernehmen. Der nächste Wechsel ersetzt diese eine Kopie. Für dauerhafte Sicherungen ein eigenes Profil speichern oder exportieren.

Die Administration startet im Dashboard. Es aktualisiert die Bestandszahlen und Teilnehmerlisten alle drei Sekunden. Die Countdowns laufen dazwischen lokal weiter. Die Navigation führt zu Spielregeln, Spielern und Chatbefehlen. Ungespeicherte Eingaben bleiben beim Wechsel zum Dashboard erhalten. Für den Spielbetrieb gelten die gespeicherten Regeln.

Im Livestream lassen sich nach Bestätigung zufällige oder gezielte Begegnungen, PvP-Anmeldungen und Bosskämpfe starten. „Jetzt auswerten“ beendet die jeweilige Teilnahmezeit und verarbeitet das Ergebnis sofort. Bei deaktiviertem Twitch bleiben die Anzeigen lesbar. Die Steuerung benötigt eine aktive Verbindung.

Die Einstellungen sind nach **Bosskampf**, **Regeneration** und **Erfahrung** gegliedert. Jedes Feld zeigt eine Erklärung und den erlaubten Zahlenbereich. Bei leeren, nicht ganzzahligen oder zu großen/kleinen Eingaben erscheint der Fehler direkt am Feld; Speichern bleibt gesperrt. Die Vorschau zeigt Bossleben, Heilung und XP-Bedarf mit den aktuellen Eingaben.

„Speichern“ ist nur bei gültigen Änderungen und einem geladenen Serverstand aktiv. Nach erfolgreichem Speichern wird die neue Revision angezeigt. „Standardwerte“ ändert zunächst nur die Eingaben. Beim Neuladen oder Schließen fragt die Administration vor dem Verwerfen ungespeicherter Änderungen nach. Scheitert die Verbindung, bleiben die Eingaben erhalten. Bei einem Revisionskonflikt muss zuerst der aktuelle Serverstand neu geladen werden.

Zusätzlicher Bedienungstest:

1. Referenzspieler leeren, auf `0` oder auf `1001` setzen: Feldhinweis sichtbar, Speichern gesperrt, keine veralteten Vorschauwerte.
2. Wieder `10` eingeben: Feldhinweis verschwindet, Vorschau und Änderungsanzeige aktualisieren sich.
3. „Neu laden“ wählen und mit „Nein“ abbrechen: Die Eingabe bleibt erhalten. Dasselbe beim Schließen prüfen.
4. Nach dem Speichern ist „Speichern“ wieder gesperrt. Die Standardwerte erneut einsetzen: Sie gelten erst nach erneutem Speichern auf dem Server.
5. Zwei Administrationen über denselben lokalen Starter-Schlüssel öffnen. In beiden ändern, in einer speichern, danach in der anderen speichern: Die zweite zeigt den Konflikt und behält ihre Eingaben. „Neu laden“ übernimmt nach Bestätigung den neuen Serverstand.

Die plattformunabhängigen Regel- und Administrationstests laufen mit `dotnet run --project v2/DinoTame.Tests`. Sie prüfen auch die Eingabegrenzen gegen die Core-Regeln, Feldzuordnungen, Vorschauänderungen und den Umgang mit geladenen, geänderten und zurückgesetzten Werten.

## Spielerverwaltung im WPF-Fenster

„Spieler verwalten“ öffnet aus der Spielregelansicht ein eigenes Fenster. „Suchen“ oder Enter sucht nach Twitch-ID, Login oder Anzeigename; auch Umlaute werden ohne Beachtung der Großschreibung gefunden. Mehr als 50 Treffer lassen sich mit „Weiter“ und „Zurück“ durchblättern. Bei leerem Suchtext werden alle vorhandenen Spieler seitenweise angezeigt.

Ein ausgewählter Spieler zeigt seine stabile Twitch-ID, Namen, Eierpaste, Fleisch, Zuschauerzeit und Dino-Sammlung. Login, Anzeigename und Ressourcen können bearbeitet werden. Ungültige Eingaben erhalten Feldhinweise; Speichern ist nur für gültige Änderungen aktiv. Twitch-ID, Streamer.bot-Zuschauerzeit und Sammlung sind in dieser Ansicht nur lesbar. Die Dino-Tabelle zeigt Spezies, Gesamtlevel, Zähmlevel, Zusatzlevel, Leben, XP und bisherige Wiederbelebungsminuten. Beim Speichern bleiben alle Dinos und der externe Minutenwert unverändert.

Beim Wechsel zu einem anderen Spieler, beim Neuladen und beim Schließen fragt das Fenster vor dem Verwerfen ungespeicherter Änderungen nach. Eine neue Suche oder ein Seitenwechsel aktualisiert nur die Trefferliste; der geöffnete Spieler samt Eingaben bleibt erhalten. Umbenannte Treffer werden auf ihrer bisherigen Seite aktualisiert; erneutes Suchen übernimmt wieder die aktuelle Suchreihenfolge. Bei einem Revisionskonflikt bleiben die eigenen Eingaben sichtbar, Speichern ist bis „Spieler neu laden“ gesperrt.

„Spieler anlegen“ erstellt über die [Spieler-API](v2/API.md) ein Profil mit Twitch-ID, Login und Anzeigename. Die ID ist dauerhaft. Vorhandene IDs werden abgewiesen. Das neue Profil öffnet sich mit leerer Sammlung, 1.000 Eierpaste und 0 Fleisch. Der aktivierte Streamer.bot-Import kann ebenfalls Spieler anlegen. Für Laden und Speichern das Programm über `v2/Start-Local.ps1` starten.

Bedienungstest:

1. Einen vorhandenen Spieler suchen und auswählen. Namen oder Fleisch ändern; Speichern muss aktiv werden. Negative Werte oder Buchstaben im Fleischfeld müssen Speichern sperren.
2. Speichern und neu laden. Revision und Ressourcen prüfen; Dino-Sammlung und Zuschauerzeit müssen unverändert bleiben.
3. Erneut ändern und einen anderen Spieler auswählen. „Nein“ erhält den bisherigen Spieler und seine Eingaben. Dasselbe beim Schließen testen.
4. Einen Spieler ohne Dinos auswählen: Die Ansicht muss die leere Sammlung und seine eigenen Ressourcen zeigen.

Die plattformunabhängigen Administrationstests prüfen auch das Spieler-Eingabemodell und den API-Client einschließlich des unveränderten Sammlungsinhalts und der Behandlung von Fehlerantworten.

## Spieler und Sammlungen: SQLite-Grundlage

`DinoTame.Storage` verwaltet Spielregeln, Spieler und Dino-Sammlungen gemeinsam in `dinotame.db`. Bestehende v2-Datenbanken werden innerhalb einer Transaktion um Spieler-, Empfangs-, Chat- und Ereignistabellen ergänzt (Schema-Version 11). Vorhandene Spielregeln, Revisionen, Spieler, Sammlungen und Watchtime-Empfangsstände bleiben erhalten. Alte Dino-Sammlungen oder Ressourcen werden nicht aus Streamer.bot importiert. Der Watchtime-Import legt bei Bedarf neue Konten mit einmaligem Startguthaben an.

- Ein Spieler wird über seine stabile Twitch-User-ID zugeordnet. Login und Anzeigename können sich ändern, ohne dass ein neuer Spieler entsteht.
- Gespeichert werden Eierpaste, Fleisch und der zuletzt aus **Streamer.bot** übernommene Zuschauerzeitwert in ganzen Minuten. Quelle ist die persistierte Twitch-User-Variable **`watchtime` in Sekunden** aus **Auto Add Watchtime**. Der getrennte Eierpaste-Zähler `dinoTame_watch_time` wird nicht verwendet. DinoTame betreibt keinen eigenen Zuschauerzeit-Zähler.
- Jeder Dino besitzt eine eigene ID und genau einen Besitzer. Spezies, Zähmlevel, Leben, Wiederbelebungsfortschritt, Erfahrungslevel und XP bleiben erhalten. Mehrere Dinos derselben Spezies sind erlaubt. Die Bosskampfgrenze „Dinos pro Spieler“ begrenzt nicht die Sammlung.
- `PlayerStore.TryCreate` legt einen Spieler mit leerer Sammlung an. Eine vorhandene Twitch-ID wird dabei nicht überschrieben. `Read` lädt Spieler und Sammlung aus demselben Datenbankstand. `TryUpdate` ersetzt den vollständigen Spielerstand einschließlich Sammlung nur bei passender Revision. Ein fehlender Spieler oder eine veraltete Revision ergibt `false`; ungültige Daten werden abgewiesen. Ein Dino, der bereits einem anderen Spieler gehört, löst einen Datenbankfehler aus und setzt die gesamte Änderung zurück.
- Die normale Spielerbearbeitung erhält die Zuschauerzeit und löst keine Regeneration aus. Der gesonderte Streamer.bot-Empfänger bestimmt neue Live-Minuten aus bestätigten Quellständen und wendet Regeneration genau einmal an. Historische Anfangswerte, Rücksetzungen, doppelte und verspätete Pakete erzeugen keine rückwirkende Gutschrift. Sekundenreste und Empfangsnummern bleiben über Neustarts erhalten. Pro voller neuer Live-Stunde werden standardmäßig 20 Eierpaste gutgeschrieben. Fleisch bleibt erhalten.

Der Server bietet Spieler-Endpunkte für Suche, Abruf, Anlegen und Bearbeiten. Die [API-Dokumentation](v2/API.md) beschreibt Anfragen, Ergebnisseiten und Fehlerfälle. Zuschauerzeit ist in der Administrations-API ausschließlich lesbar; beim Bearbeiten eines Spielers bleibt der von Streamer.bot übernommene Stand erhalten. Die WPF-Spielerverwaltung verwendet diese Endpunkte für Suche, Abruf und Bearbeitung.

Die Tests unter `DinoTame.Tests` verwenden eigene temporäre Datenbanken und prüfen Speicherung, Spielersuche, Besitzerzuordnung, Eingabeprüfung, Revisionskonflikte, vollständigen Rollback, Migration, Watchtime-Gutschriften und das Streamer.bot-Skript bei Antwortverlust. `v2/verify_server.py` prüft zusätzlich die HTTP-Endpunkte einschließlich getrennter Importschlüssel, paralleler Zustellung und Serverneustarts.

## Streamer.bot auf getrenntem PC

Streamer.bot läuft auf einem anderen PC. Die Entwicklung wird zunächst fortgesetzt; der echte Verbindungstest mit beiden Rechnern erfolgt am Ende. Die Bridge unterstützt eine konfigurierbare API-Basisadresse über `dinotame_v2_server_url`, inklusive HTTPS und Basispfaden. Der Entwicklungsserver bleibt lokal gebunden. Den geschützten Zugang und die tatsächliche Kopplung richten wir beim Abschlusstest ein.

Mit `pwsh -NoProfile -File .\v2\Start-Local.ps1 -EnableStreamerBot` lässt sich später der Empfang aktivieren. Der [Verbindungsplan](v2/StreamerBot/README.md) beschreibt Adresse, getrennten Schlüssel und [ForwardWatchTime.cs](v2/StreamerBot/ForwardWatchTime.cs). Der Quellzähler wird nur gelesen. Ohne den Schalter bleibt der Import deaktiviert.

## Chatbefehle: programmierte Grundlage

Die Befehlslogik für Registrierung, Sammlung, Dino-Details, Fleisch, Eierpaste, Watchtime, Füttern und Hilfe ist vorhanden. Pro Befehl werden Auslöser, Aktivierung, Live-/Offline-Freigabe, Mindestrolle und Pause gespeichert. Standardmäßig ist Füttern nur live erlaubt, die Informationsbefehle funktionieren auch offline. Ohne konfigurierte Kanal-ID ist die tatsächliche Verarbeitung deaktiviert.

Ein interner Chat-Verarbeiter benötigt eine erneuerbare 30-Sekunden-Kanal-Lease. Nur deren aktueller Besitzer darf Nachrichten verarbeiten. Nachrichten-IDs werden dauerhaft berücksichtigt, sodass wiederholte Zustellungen weder Spielaktionen noch Antworten erneut auslösen. Fütterung, Fleischverbrauch, Revision, Pause und Nachrichtenmarkierung werden atomar gespeichert. Die [Chat-Dokumentation](v2/Chat/README.md) beschreibt die Befehle und die noch offene Twitch-Anbindung.

„Chatbefehle verwalten“ öffnet die WPF-Einstellungen für Kanal-ID, Befehlsnamen, Aktivierung, Mindestrollen, Live-/Offline-Freigaben und Pausen. Doppelte Namen und ungültige Eingaben sperren Speichern; ungespeicherte Änderungen und Revisionskonflikte werden berücksichtigt. „Befehle zurücksetzen“ stellt die Befehlsvorgaben wieder her und erhält die eingetragene Kanal-ID.

Die Vorschau verwendet die aktuellen Eingaben, eine ausdrücklich eingegebene Twitch-Spieler-ID, Rolle und Live-Phase. Sie liest gespeicherte Spielerdaten, schreibt aber keine Spielerstände, Pausen oder Nachrichtenmarkierungen und sendet nichts an Twitch. Änderungen an den Eingaben machen ein vorheriges Vorschauergebnis ungültig. Pausen und Kanalbindung werden in der Vorschau nicht simuliert. Die API stellt dafür `GET/PUT /chat/settings` sowie `POST /chat/preview` bereit.

`DinoTame.Twitch` verbindet die Befehlslogik mit EventSub-WebSockets und der Helix-API. Der Adapter bleibt standardmäßig deaktiviert. Rollen und IDs stammen aus dem Twitch-Ereignis, der Live-Status aus einer API-Abfrage vor der Verarbeitung. Kanal-Lease, Wiederverbindung, begrenzte Warteschlange und Versandabstände sind implementiert.

Mit `-EnableTwitch` lässt sich im Chatfenster über „Twitch-Konto“ ein Bot-Konto anmelden. Der Server erneuert die Token selbständig. Die [Chat-Dokumentation](v2/Chat/README.md) beschreibt Einrichtung und Grenzen der Zustellung. Echte Anmeldung, Versand und die gemeinsame Bedienungsprüfung bleiben für den Abschlusstest offen.

Die abhakbare Aufgabenliste liegt in [TODO.md](TODO.md).

## Stand der ersten Entwicklungsversion

- **Core** berechnet Bossleben nach eindeutigen Spielern. Bei fünf Referenzspielern erhöht jeder weitere Spieler das Leben um 12 Prozent des Grundwerts. Bis zu drei unterschiedliche Dinos je Spieler sind voreingestellt. Mehrere Dinos derselben Spezies sind möglich.
- **Regeneration** verwendet neu gutgeschriebene Live-Minuten aus Streamer.bot. Der Import ist wiederholbar und über Neustarts abgesichert; die tatsächliche Verbindung muss nach Anleitung aktiviert werden. Fleisch heilt lebende Dinos.
- **Erfahrung** berücksichtigt XP-Übertrag, Levelgrenze und den Schutz bereits erreichter Level. Die Berechnung der individuellen Attributzuwächse steht aus.
- **Speicherung** verwaltet Regeln, Spieler, Ressourcen und Dino-Sammlungen in SQLite. Änderungen sind durch Revisionen geschützt und werden atomar gespeichert. Die Server-API stellt Spielregeln sowie Suche, Abruf, Anlegen und Bearbeiten von Spielern bereit.
- **Admin** bietet Spielregeln, Spielerverwaltung und Chat-Einstellungen mit einer Vorschau ohne Spieländerungen. Die Ansichten schützen ungespeicherte Eingaben und berücksichtigen Revisionskonflikte.
- **GitHub Actions** baut die Windows-Administration und den Linux-Server, prüft die Regeln und testet die SQLite-Speicherung einschließlich Serverneustart.

## Weitere Entwicklung

1. Weitere Spielaktionen auf der vorhandenen Befehlslogik aufbauen.
2. Den gemeinsamen Verbindungstest mit Streamer.bot auf dem anderen PC **am Ende** durchführen. Keine automatische Übernahme alter Sammlungen.
3. Bossmechaniken mit festen Krit-Chancen und reproduzierbare Simulationen implementieren.
4. OBS und Viewer anbinden. Den [Proxmox-Betrieb mit HTTPS-Administration](v2/deploy/README.md) auf der Ziel-VM prüfen.
5. Später öffentliche Spieleransicht mit Twitch-Login, Extension und Expeditionen prüfen.

Der lokale Testserver ist für die Entwicklung auf einem Rechner vorgesehen. Keine Ports freigeben. Die laufende Stream-Installation und die Home-Assistant-VM werden beim Test nicht angesprochen.
