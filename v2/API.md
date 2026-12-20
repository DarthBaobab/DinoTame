# Lokale DinoTame-API

Basisadresse: `http://127.0.0.1:5178`. Administrationsaufrufe benötigen `Authorization: Bearer <DINOTAME_ADMIN_KEY>`. Der lokale Starter setzt diesen Schlüssel für Server und Administration. Der Streamer.bot-Import verwendet einen getrennten Schlüssel, siehe unten. JSON-Anfragen verwenden `Content-Type: application/json`.

## Spielereignisse und Sicherungen

Diese Endpunkte benötigen den Admin-Schlüssel. Der Import- und der Bossstatus-Schlüssel gewähren keinen Zugriff.

- `GET /events?q=Rex&category=Jagd&limit=50` liefert `items`, `hasMore` und die vorhandenen `categories`. Alle Parameter sind optional. Die Suche prüft Spielerlogin, Twitch-ID, Dino-ID, Art und Beschreibung. `limit` erlaubt 1 bis 100 Einträge. Für die nächste Seite `before` auf die letzte erhaltene ID setzen. Ungültige Filter ergeben HTTP 400.
- Die Ereignisfelder heißen `id`, `at` (UTC), `category`, `userId`, `login`, `dinoId` und `message`. Spieler- und Dinoangaben können leer sein. Erfolgreiche Spieländerungen und Protokolleinträge werden in derselben SQLite-Transaktion gespeichert. Vorschauen und doppelte Chatnachrichten erzeugen keine Spielereignisse.
- `GET /backups` liefert `folder`, `intervalMinutes`, `keep`, `error` und `files`. Jede Datei enthält `name`, `kind` (auto, manual oder upgrade), `created` und `bytes`.
- `POST /backups` ohne Inhalt erstellt eine manuelle Sicherung. Nach SQLite-Integritäts- und Fremdschlüsselprüfung liefert der Server die aktualisierte Liste. Bei HTTP 503 den Speicherort und die Berechtigungen prüfen. Nach einem Timeout erst die Liste erneut abrufen. Es gibt keinen HTTP-Endpunkt zum Überschreiben der laufenden Datenbank.

## Gemeinsame Einstellungen

`GET /settings/bundle` liest `game` (Spielregeln) und `chat` (Chatregeln) jeweils mit `revision` und `rules` in derselben SQLite-Transaktion. Beide Endpunkte benötigen den Admin-Schlüssel.

`PUT /settings/bundle` erwartet den vollständigen gemeinsamen Stand mit beiden bisherigen Revisionen und unveränderter Kanal-ID. Bei Erfolg liefert der Server beide neuen Stände mit jeweils um eins erhöhter Revision. Ungültige Werte ergeben HTTP 400. Ein Kanal- oder Revisionskonflikt ergibt HTTP 409. In beiden Fällen bleibt die Datenbank unverändert.

Die WPF-Datei ist ein separates Format mit `version` 1, `name`, `game` und `chat`. Die beiden Regelobjekte stehen dort direkt ohne Revision. Die Kanal-ID muss leer sein. Die Anwendung prüft beim Import alle Felder und akzeptiert höchstens 256 KiB. Den Ablauf beschreibt die [Profilverwaltung](../README.md#balancing-profile-und-json-dateien).

## Administrationsdashboard

`GET /dashboard` benötigt den Admin-Schlüssel. Die Antwort enthält `twitch` (Verbindungsstatus), `data` und bei passender Bossanmeldung die geschätzte Siegquote `winPercent`. Die Bestandszahlen betreffen die ganze Datenbank. Die Runden und Herausforderungen gelten für den eingestellten Kanal. Alle Zeitstempel sind Unix-Millisekunden.

`POST /dashboard/events` benötigt ebenfalls den Admin-Schlüssel. Die WPF-Anwendung sendet `channel`, `action` und `key` aus dem letzten Stand. Für `spawn` und `resolve` gilt `data.encounterKey`, für `arena`, `boss` und `finish` gilt `data.arenaKey`. Der Server prüft den Stand der jeweiligen Runde einschließlich Anmeldungen und Chatkonfiguration erneut. Ein veralteter Stand erfordert eine neue Abfrage.

- `spawn` startet eine 90-Sekunden-Begegnung. Ohne `target` entscheidet der Zufall, sonst gelten der Katalogname und `level` von 5 bis 150 in Fünferschritten.
- `arena` startet eine PvP-Anmeldung. `boss` erwartet in `target` einen exakten Bossgruppennamen. Beide beachten Arenapause und Live-Freigabe.
- `resolve` wertet die Begegnung aus. `finish` schließt Arena oder Bosskampf ab. Die normale Auswertung einschließlich aller Einsätze und Belohnungen erfolgt sofort.

Der verbundene Twitch-Prozessor prüft den Livestatus vor Starts und versendet Ankündigungen. Die Antwort enthält `applied` und `message`. Bei einem Timeout zuerst den Stand neu laden. Ein nicht bestätigter Chatversand macht eine gespeicherte Aktion nicht rückgängig.

## Bossanmeldung für externe Anzeigen

`GET http://127.0.0.1:5178/boss/status` liefert nur zusammengefasste Daten. Für einen separaten lokalen Dienst beim Serverstart optional `DINOTAME_BOSS_STATUS_KEY` setzen (mindestens 32 Zeichen, unterschiedlich von Admin- und Streamer.bot-Schlüssel). Der Dienst sendet `Authorization: Bearer <DINOTAME_BOSS_STATUS_KEY>`. Dieser Schlüssel erlaubt ausschließlich das Lesen des Bossstatus. Ohne separaten Schlüssel ist der Endpunkt nur mit Adminzugriff verfügbar. Schlüssel gehören in den lokalen Dienst, niemals in eine Browserquelle oder URL.

Außerhalb einer offenen Bossanmeldung, also auch in der PvP-Arena, lautet die Antwort `{"active":false,"registration":null}`. Beispiel während der Anmeldung mit fiktiver Prognose

```json
{
  "active": true,
  "registration": {
    "boss": "Dragon Alpha",
    "rank": 39,
    "tier": 4,
    "difficulty": "Extrem",
    "deadlineUnixMs": 1900000000000,
    "registered": 15,
    "limit": 20,
    "eligible": 15,
    "players": 5,
    "winPercent": 51,
    "trials": 100,
    "rewardXp": 1200
  }
}
```

Alle zwei bis fünf Sekunden abrufen und den Countdown lokal aus der UTC-Frist in Millisekunden berechnen. Bei Fristablauf ausblenden. Eine volle Gruppe wartet ebenfalls bis zur Frist.

- `registered` zählt belegte Plätze. `limit` entspricht dem bei Öffnung gespeicherten `rules.bossDinoLimit` (Standard 20, einstellbar von 1 bis 250). Zusätzlich gilt das Limit pro Spieler. Das Gesamtlimit gilt für Live-Bossanmeldungen. Der Simulator erlaubt weiterhin größere Testteams.
- `eligible` zählt aktuell kampffähige angemeldete Dinos. `players` zählt deren unterschiedliche Besitzer und bestimmt die Boss-HP.
- `rank`, `tier` und `difficulty` folgen der [Referenzmessung](Chat/Bossvergleich.md). Die Plätze 1–15 sind leicht, 16–27 normal, 28–34 schwer, 35–41 extrem und 42–45 legendär.
- `rewardXp` gibt die aktuelle Siegprämie je teilnehmendem Dino an. Maßgeblich sind die Einstellungen bei Kampfbeginn. Unter `/chat/settings` behalten die ersten vier Stufen ihre bisherigen JSON-Feldnamen. Für I bis V gelten der Reihe nach `miniXp`, `gammaXp`, `betaXp`, `alphaXp` und `legendaryXp` (je 0 bis 10.000). Bei älteren Spielständen ergänzt der Server für Stufe V den Standardwert 2.400.
- `winPercent` ist der geschätzte Prozentsatz gewonnener Kämpfe für genau diese Besetzung. Ohne kampffähige Dinos ist er `null` bei `trials: 0`. Sonst laufen 100 Kämpfe mit festen Zufallsstartwerten, aktuellem Leben, Leveln, Bossfähigkeiten und denselben Regeln wie bei der Auswertung. Bei gleicher Besetzung und unveränderten Regeln wird das Ergebnis wiederverwendet. Auch 0 oder 100 Siege sind keine Garantie.

## Spieler suchen

`GET /players?q=rex&offset=0&limit=50`

`q` ist optional und sucht nach einer Zeichenfolge in Twitch-ID, Login und Anzeigename. Groß-/Kleinschreibung wird invariant behandelt, einschließlich Umlauten. Äußere Leerzeichen werden entfernt. `%` und `_` werden als normale Zeichen behandelt. Ohne Suchtext werden alle Spieler seitenweise geliefert.

- `q`: höchstens 128 Zeichen nach Entfernen äußerer Leerzeichen.
- `offset`: Anzahl übersprungener Treffer, ab 0; Standard 0.
- `limit`: 1 bis 100; Standard 50.
- Reihenfolge: Login ohne Beachtung der Großschreibung, danach Twitch-ID als Zeichenfolge. Gleichnamige Spieler bleiben durch ihre Twitch-ID getrennt.

Antwort `200`:

```json
{
  "items": [
    {
      "revision": 1,
      "player": {
        "twitchUserId": "12345",
        "login": "test_spieler",
        "displayName": "TestSpieler",
        "eggPaste": 0,
        "meat": 0,
        "streamerBotWatchMinutes": 0
      },
      "dinoCount": 0
    }
  ],
  "offset": 0,
  "limit": 50,
  "hasMore": false
}
```

`hasMore` zeigt an, ob es weitere Treffer gibt. Die Suche lädt keine vollständigen Dino-Sammlungen. Einzelne Seiten stammen jeweils aus dem zum Anfragezeitpunkt verfügbaren Stand.

## Spieler samt Sammlung laden

`GET /players/12345`

Antwort `200`: `PlayerSnapshot` mit `revision`, `player` (wie oben) und `dinos`. Ein Dino enthält `id`, `species`, `tameLevel`, `hpPercent`, `deadMinutes`, `earnedLevels`, `xp` und das berechnete `level`. Die Sammlung wird nach Dino-ID sortiert ausgegeben. Ein unbekannter Spieler ergibt `404`.

## Spieler anlegen

`POST /players`

```json
{
  "twitchUserId": "12345",
  "login": "test_spieler",
  "displayName": "TestSpieler"
}
```

Antwort `201` mit dem neuen `PlayerSnapshot` und `Location: /players/12345`. Der Spieler beginnt mit Revision 1, leerer Sammlung, 1.000 Eierpaste, 0 Fleisch und 0 Zuschauerzeit. Eine vorhandene Twitch-ID ergibt `409` und wird nicht überschrieben.

Die ID ist eine positive Zahl als Zeichenfolge ohne führende Nullen (höchstens 32 Zeichen). Login: 1–64 ASCII-Buchstaben, Ziffern oder Unterstriche. Anzeigename: 1–128 Zeichen, nicht nur Leerraum; Nullzeichen sind nicht erlaubt. Eine Prüfung gegen die Twitch-API findet noch nicht statt.

## Spielerstand bearbeiten

`PUT /players/12345`

```json
{
  "revision": 1,
  "login": "test_spieler",
  "displayName": "TestSpieler",
  "eggPaste": 25,
  "meat": 9,
  "dinos": [
    {
      "id": "10000000-0000-0000-0000-000000000001",
      "species": "Rex",
      "tameLevel": 150,
      "hpPercent": 52.5,
      "deadMinutes": 0,
      "earnedLevels": 2,
      "xp": 31
    }
  ]
}
```

Alle sechs Felder auf oberster Ebene sind Pflichtfelder. `dinos` ersetzt bewusst die gesamte Sammlung; eine leere Liste entfernt alle Dinos aus diesem Spielerstand. Ein fehlendes oder `null` gesetztes `dinos` ist ungültig. Mehrere Dinos derselben Spezies sind erlaubt, jede Dino-ID muss eindeutig sein. Ressourcen dürfen nicht negativ sein. Für neue Dinos muss der Client eine neue, nicht leere GUID vergeben. Beim Speichern auch `nickname` (Text oder null) und `favorite` (boolesch) zurücksenden, sonst werden beide zurückgesetzt.

Die Twitch-ID wird ausschließlich durch den Pfad bestimmt. `twitchUserId`, `player` und `streamerBotWatchMinutes` sind keine erlaubten Felder der Änderungsanfrage. Unbekannte Felder auf oberster Ebene und fehlende Pflichtfelder werden mit `400` abgewiesen. Ein vollständiger GET-Spielerstand kann daher nicht unverändert als PUT-Anfrage gesendet werden: Der Client erstellt daraus das obige Bearbeitungsformat. Die empfangenen Dino-Objekte können dabei wiederverwendet werden; `level` wird vom Server aus den gespeicherten Levelwerten berechnet.

Antwort `200`: der gespeicherte `PlayerSnapshot` mit um 1 erhöhter Revision. Bei veralteter Revision oder einer bereits einem anderen Spieler zugeordneten Dino-ID folgt `409`. Ressourcen, Sammlung und Revision bleiben dann vollständig unverändert. Der Client muss den aktuellen Spielerstand laden und seine Änderung prüfen; nicht automatisch mit neuer Revision überschreiben.

`streamerBotWatchMinutes` ist für die Administration ausschließlich lesbar. Ein PUT erhält den aktuellen Wert und löst keine Zeitgutschrift, Heilung oder Belohnung aus. Die Streamer.bot-Anbindung verwendet den nachfolgenden gesonderten Übertragungsweg.

## Streamer.bot-Watchtime importieren

`POST /integrations/streamerbot/watch-time`

Dieser Endpunkt verwendet ausschließlich `Authorization: Bearer <DINOTAME_STREAMERBOT_KEY>`. Der Admin-Schlüssel gilt hier nicht; der Importschlüssel erlaubt keine Administrationsaufrufe. Der Server aktiviert den Empfang nur bei gesetztem, mindestens 32 Zeichen langem Importschlüssel, der vom Admin-Schlüssel abweicht. Ohne Konfiguration antwortet der Import mit `503`.

```json
{
  "sourceId": "10000000-0000-0000-0000-000000000001",
  "sequence": 1,
  "twitchUserId": "12345",
  "login": "test_spieler",
  "displayName": "TestSpieler",
  "counterSeconds": 720000,
  "isLive": true
}
```

Alle Felder sind Pflichtfelder; unbekannte Felder werden abgewiesen. `sourceId` ist eine feste, nicht leere GUID der Quelle. `sequence` ist eine persistierte, positive und aufsteigende Lieferungsnummer. Sie darf Lücken haben und wird je Spieler auf Reihenfolge geprüft. `counterSeconds` ist der nicht negative absolute Wert der persistierten Twitch-Variable `watchtime`, kein Delta. Das [Übertragungsskript](StreamerBot/ForwardWatchTime.cs) liest die Quelle und verwaltet Nummern sowie ausstehende Lieferungen.

Antwort `200`:

```json
{
  "status": "initialized",
  "acceptedSequence": 1,
  "counterSeconds": 720000,
  "creditedMinutes": 0,
  "totalCreditedMinutes": 0,
  "playerRevision": 1
}
```

`playerRevision` hängt vom vorherigen Spielerstand ab; 1 gilt für einen erstmals angelegten Spieler. Bekannte Spieler behalten Namen, Fleisch und XP. Unbekannte Twitch-IDs werden mit den gelieferten Identitätsangaben, leerer Sammlung, 1.000 Eierpaste und 0 Fleisch angelegt. Der angezeigte Watchtime-Stand ist `counterSeconds / 60`, abgerundet.

| Status | Wirkung |
| --- | --- |
| `initialized` | Erster Stand ist nur Ausgangswert, keine rückwirkende Gutschrift. |
| `applied` | Neue positive Sekundendifferenz einer Live-Meldung übernehmen; Sekundenreste sammeln. |
| `resumed` | Erste Live-Meldung nach einer Offline-Meldung; neue Differenz des Live-Zählers berücksichtigen. |
| `reset` | Kleinerer Zählerwert setzt nur den neuen Ausgangswert. |
| `offline` | Stand aktualisieren, keine neue Zeit gutschreiben. |
| `duplicate` | Dieselbe Nummer und dieselben Nutzdaten wurden bereits verarbeitet. Keine Änderung. |
| `stale` | Eine spätere Nummer wurde bereits verarbeitet. Keine Änderung; Antwort enthält den aktuellen Empfangsstand. |

`creditedMinutes` ist die Gutschrift dieses Aufrufs, `totalCreditedMinutes` die Summe seit dem ersten Abgleich. Nur neue ganze Minuten werden nach den aktuellen Spielregeln auf Heilung und Wiederbelebung angewendet. Verbleibende verdiente Sekunden bleiben erhalten, auch über Rücksetzungen hinweg. Jede überschrittene volle Stunde in `totalCreditedMinutes` ergibt `rules.hourlyPaste` Eierpaste (0–10.000, Standard 20). Bei 0 entfällt die Auszahlung.

Empfangsstand, Dinos und Spielerrevision werden in einer Transaktion gespeichert. Doppelte und veraltete Lieferungen erhöhen die Revision nicht. Jede neu akzeptierte Lieferung an einen bereits vorhandenen Spieler erhöht seine Revision; eine gleichzeitig veraltete Admin-Bearbeitung muss deshalb neu laden. Die Quelle darf ihren Zähler weiterhin nur aus Live-Zeit bilden. Manuelle Erhöhungen können nicht von neu verdienter Watchtime unterschieden werden.

Die Datenbank bindet sich an die erste erfolgreich authentifizierte Quell-ID. Eine andere Quelle oder dieselbe Nummer mit abweichendem Inhalt ergibt `409` ohne Datenänderung. Der Client muss die originale ausstehende Lieferung behalten und darf einen solchen Konflikt nicht durch blindes Erhöhen der Nummer umgehen. Konfiguration und Aktivierung stehen in der [Streamer.bot-Anleitung](StreamerBot/README.md).

## Chat-Einstellungen und Vorschau

`GET /chat/settings`, `PUT /chat/settings` und `POST /chat/preview` gehören zur Administrations-API. Einstellungen haben eine eigene Revision. Die Vorschau schreibt keine Spieldaten und sendet keine Twitch-Nachrichten. Formate, Standardbefehle, Rollen und Pausen beschreibt die [Chat-Dokumentation](Chat/README.md). Der Twitch-Adapter ist implementiert und bleibt standardmäßig deaktiviert; die echte Anmeldung wird beim Abschlusstest eingerichtet.

`GET /chat/connection` benötigt ebenfalls den Administrationsschlüssel und liefert beispielsweise `{"enabled":false,"state":"disabled"}`. `enabled` beschreibt die ausdrückliche Aktivierung des Adapters, nicht den Erfolg der Verbindung. Weitere Zustände sind `configuration-required`, `waiting-for-channel`, `another-processor`, `connecting`, `connected`, `login-required`, `retrying` und `stopped`. Diese Abfrage aktiviert nichts und gibt keine Zugangsdaten zurück.

## Fehler

| Status | Bedeutung |
| --- | --- |
| `400` | Ungültige Eingabe, fehlende Pflichtfelder, ungültiges JSON oder unbekannte Bearbeitungsfelder. |
| `401` | Der für den Endpunkt passende Schlüssel fehlt oder stimmt nicht. |
| `404` | Spieler ist nicht angelegt. |
| `409` | Twitch-ID bereits angelegt, veraltete Revision, Konflikt bei der Dino-Zuordnung oder abweichende Importquelle/-lieferung. |
| `503` | Streamer.bot-Import ist nicht aktiviert. |

Explizite Fehler der Spieler-Endpunkte verwenden Problem-JSON mit `status`, `title` und `detail`. Bei vom HTTP-Framework abgewiesenen Anfragen (etwa ungültigem JSON) kann der Antwortkörper leer sein. Clients müssen den HTTP-Status unabhängig vom Antwortkörper auswerten.

## Tests

`dotnet run --project v2/DinoTame.Tests` prüft Regeln, Administration, SQLite, das Streamer.bot-Skript mit nachgebildeter CPH-Schnittstelle sowie den Twitch-Adapter mit simulierten API-/WebSocket-Verbindungen. Für HTTP-Tests im Ordner `v2` den Server mit `dotnet publish DinoTame.Server -c Release -o publish` bauen und `python verify_server.py` ausführen. Dafür muss Port 5178 frei sein. Die Tests starten eigene Server mit temporären Datenbanken, prüfen Spieler-API, Watchtime-Import, Chat-Vorschau, Verbindungsstatus und Neustarts und stoppen ihre Prozesse anschließend. Twitch-Zugangsdaten aus der Umgebung werden im HTTP-Test ausdrücklich entfernt; es wird keine echte Twitch-Verbindung hergestellt.

## Optionaler Viewer

GET /internal/viewer/players/{id} auf Loopback 5178 erfordert ausschließlich Bearer DINOTAME_VIEWER_KEY. Ohne Konfiguration folgt 503. Der Adminport antwortet mit 403. Bei unbekannter ID enthält die Antwort nur commands. Sonst kommen player (displayName, eggPaste, meat) und dinos hinzu. Die erlaubten Befehlsnamen stammen aus der Viewer-Rolle. Live-Phase, Pausen und tatsächliche Ausführbarkeit prüft weiterhin der Chat.

Der separate Dienst auf 127.0.0.1:5180 akzeptiert nur den konfigurierten öffentlichen Host. GET /api/me verwendet die Sitzung, weist Query-Parameter ab und liefert 401 ohne Sitzung bzw. 503 bei Spielserverausfall. POST /auth/logout benötigt den eigenen Origin und X-Logout mit Wert 1. Siehe [Betrieb](deploy/Viewer.md).

Nach dotnet build DinoTame.slnx -c Release mit freien Ports 5178 und 5180 den Integrationstest mit dotnet run --no-build -c Release --project DinoTame.Tests -- --viewer starten. Er erzeugt ausschließlich temporäre Testschlüssel und synthetische Sitzungen. Für die Browserprüfung node verify_viewer.cjs mit installiertem Playwright und Edge ausführen. Optional den lokalen Pfad zur v2.html als Argument für die Vorschau übergeben.
