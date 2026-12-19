# Streamer.bot-Watchtime an DinoTame anbinden

Die lokale Streamer.bot-Konfiguration wurde nur gelesen. Dort heißt die zuständige Aktion **Auto Add Watchtime**. Sie erhöht die persistierte Twitch-User-Variable **`watchtime` in Sekunden** nur bei `isLive == true`. **Get Watchtime User** formatiert denselben Sekundenwert. `dinoTame_watch_time` gehört dagegen zur Eierpaste-Staffelung und wird nicht verwendet.

[ForwardWatchTime.cs](ForwardWatchTime.cs) liest den vorhandenen Wert und überträgt ihn an DinoTame. Das Skript erhöht oder löscht `watchtime` nicht, zählt selbst keine Zuschauer und verändert die bisherige Eierpaste-Aktion nicht.

## Aufbau und späterer Abschlusstest

Streamer.bot läuft auf einem anderen PC. Zunächst wird DinoTame weiterentwickelt; Einrichtung und echter Verbindungstest mit beiden PCs folgen am Ende. Lokale automatisierte Tests verwenden weiterhin isolierte Datenbanken und nachgebildete Streamer.bot-Aufrufe.

Die Bridge unterstützt dafür die persistierte allgemeine Global-Variable **`dinotame_v2_server_url`** mit der Basisadresse der **DinoTame-API**, beispielsweise `https://dinotame.example.test/api/` (durch die tatsächliche Adresse ersetzen). Der Importpfad wird angehängt; ein Basispfad wie `/api/` bleibt erhalten. Für einen entfernten Rechner ist HTTPS erforderlich. HTTP ist für Loopback-Verbindungen erlaubt, etwa beim lokalen Entwickeln oder über einen verschlüsselten lokalen Tunnel. Zertifikatsprüfung bleibt aktiv, Weiterleitungen werden nicht verfolgt.

Der Entwicklungsserver lauscht weiterhin auf `127.0.0.1:5178`. Für den späteren Zugriff vom Streamer.bot-PC wird ein geschützter HTTPS-Zugang oder Tunnel davor eingerichtet. Die Adresse konfiguriert das Skript; sie öffnet selbst keine Ports und ändert keine Firewall. Ohne `dinotame_v2_server_url` verwendet die Bridge für lokale Entwicklung `http://127.0.0.1:5178/`.

## Aktivierung beim Abschlusstest

1. Im Repository starten:

   ```powershell
   pwsh -NoProfile -File .\v2\Start-Local.ps1 -EnableStreamerBot
   ```

   Der Starter erzeugt beim ersten Aufruf `v2/data/streamerbot.key` und verwendet den Inhalt anschließend bei jedem Start mit `-EnableStreamerBot` wieder. Der Importschlüssel ist getrennt vom temporären Administrationsschlüssel. Ohne den Schalter ist der Import deaktiviert. Die Schlüsseldatei liegt im von Git ausgeschlossenen Datenordner.

2. Auf dem Streamer.bot-PC unter **Global Variables → Persisted Globals** die Textvariablen **`dinotame_v2_watch_key`** (Inhalt der Schlüsseldatei des DinoTame-Servers) und **`dinotame_v2_server_url`** (dessen erreichbare API-Basisadresse) anlegen. Das sind allgemeine persistierte Globals, keine Twitch-User-Variablen.

3. In der vorhandenen Aktion **Auto Add Watchtime** **nach** dem bestehenden Zählercode eine neue **Execute C# Code**-Subaktion hinzufügen und den vollständigen Inhalt von `ForwardWatchTime.cs` einfügen. Die Aktion muss nacheinander laufen, nicht parallel; das Übertragungsskript nur einmal hinzufügen. Es benötigt die Argumente des vorhandenen **Twitch → General → Present Viewers**-Triggers, insbesondere `isLive`. Keinen zusätzlichen Zuschauerzeit-Timer anlegen.

4. Im C#-Editor kompilieren. Falls nötig die Referenzen `System.Net.Http.dll` und die mit Streamer.bot ausgelieferte `Newtonsoft.Json.dll` ergänzen. Das Skript wurde lokal gegen die Originalschnittstellen von **Streamer.bot 1.0.7**, **Newtonsoft.Json 13.0.3** und **.NET Framework 4.8.1** kompiliert. Zusätzlich laufen Verhaltenstests mit einer nachgebildeten CPH-Schnittstelle.

5. Bei einer regulären Live-Aktualisierung übernimmt DinoTame die Identität und den Watchtime-Stand. In der Administration **Spieler verwalten → Suchen → Spieler auswählen**. Nach weiteren Aktualisierungen **Spieler neu laden** wählen. Die Anzeige zeigt ganze Minuten; die Sekundenreste für Gutschriften bleiben in der Datenbank erhalten.

Test-Trigger mit `isTest == true` werden vom Übertragungsskript übersprungen. Der erste Stand pro Zuschauer dient nur als Ausgangswert. Alte Watchtime erzeugt keine rückwirkende Heilung, Wiederbelebung oder Ressourcenbelohnung.

Die bestehende Streamer.bot-Aktion wurde nicht automatisch geändert. Aktiviert wird die Verbindung durch den obigen Starter-Schalter und das Hinzufügen der neuen Subaktion.

## Verhalten bei Wiederholungen und Rücksetzungen

- Eine feste Quell-ID steht in der persistierten Global-Variable `dinotame_v2_watch_source_id`. Die Datenbank bindet sich bei der ersten erfolgreichen Lieferung an diese Quelle. Eine zweite, andere Quelle wird abgewiesen.
- Die persistierte Global-Variable `dinotame_v2_watch_sequence` und die Twitch-User-Variable `dinotame_v2_watch_delivery` enthalten Nummern und ausstehende Lieferungen. Eine Lieferung wird vor dem Senden gespeichert und erst nach Bestätigung abgeschlossen. Diese Variablen nicht als Watchtime-Zähler zurücksetzen oder löschen.
- Bei Verbindungsfehlern oder verlorenen Antworten wird zuerst dieselbe Lieferung mit derselben Nummer und demselben Inhalt erneut gesendet. Erst danach folgt ein neuerer Quellstand. Unveränderte Sekundenwerte und unveränderte Live-/Profilangaben werden nicht erneut gesendet.
- Der Empfänger ignoriert bereits verarbeitete und verspätete Lieferungen. Eine Nummer mit abweichenden Nutzdaten ergibt einen Konflikt; es wird nichts überschrieben. Ein älterer ausstehender Sendestand kann eine bereits weiter fortgeschrittene Nummer aufholen. Quell-ID und Sendestände daher gemeinsam sichern; nach Verlust oder widersprüchlicher Wiederherstellung zuerst die persistierten Globals aus der Sicherung wiederherstellen.
- Ein kleinerer Sekundenwert gilt als Rücksetzung. Diese Meldung setzt nur den neuen Ausgangswert; sie erzeugt keine Zeitgutschrift. Bereits verdiente Sekundenreste bleiben erhalten. Die erste Meldung nach Initialisierung oder Rücksetzung wird nicht rückwirkend angerechnet.
- Offline-Meldungen aktualisieren den Ausgangsstand ohne neue Gutschrift. Neue positive Differenzen einer Live-Meldung werden in ganze Minuten umgerechnet. Das setzt voraus, dass die verwendete Quellaktion weiterhin nur echte Live-Zeit auf `watchtime` addiert. Manuelle Erhöhungen oder historische Importe während des laufenden Abgleichs können nicht von neu verdienter Zeit unterschieden werden.
- Neue gutgeschriebene Minuten heilen lebende Dinos und erhöhen bei toten Dinos die Wiederbelebungszeit nach den aktuellen Regeln. Empfangsstand, Regeneration und Spielerrevision werden gemeinsam gespeichert. Nach jeweils 60 gutgeschriebenen Live-Minuten zahlt DinoTame standardmäßig 20 Eierpaste. Das gilt auch über Sitzungsgrenzen hinweg. Neue IDs starten einmalig mit 1.000 Eierpaste, 0 Fleisch und leerer Sammlung. Der Import liest weder v1-Guthaben noch Kibble-Einstellungen.

HTTP-Fehler werden ohne Schlüssel oder rohe Nutzdaten im Streamer.bot-Log gemeldet:

| Status | Prüfen |
| --- | --- |
| `401` | Stimmt `dinotame_v2_watch_key` mit der Schlüsseldatei des gestarteten Servers überein? |
| `400` | Ist `watchtime` weiterhin ein nicht negativer Sekundenwert, und enthält der Twitch-Datensatz gültige Identitätsangaben? |
| `409` | Sind Quell-ID und ausstehende Lieferung unverändert? Läuft nur eine Kopie des Skripts? |
| `503` | Läuft der Starter mit `-EnableStreamerBot`? |

## Dokumentierte Streamer.bot-Schnittstellen

Das Skript verwendet [GetTwitchUsersVar](https://docs.streamer.bot/api/csharp/methods/twitch/globals/get-twitch-users-var) für die bestehende Zeit, [GetTwitchUserVarById](https://docs.streamer.bot/api/csharp/methods/twitch/globals/get-twitch-user-var-by-id) und [SetTwitchUserVarById](https://docs.streamer.bot/api/csharp/methods/twitch/globals/set-twitch-user-var-by-id) für den Sendestand sowie [GetGlobalVar](https://docs.streamer.bot/api/csharp/methods/core/globals/get-global-var) und [SetGlobalVar](https://docs.streamer.bot/api/csharp/methods/core/globals/set-global-var) für die Quell-ID und Nummern. Die Live-Information stammt aus dem [Present-Viewers-Trigger](https://docs.streamer.bot/api/triggers/twitch/general/present-viewers).
