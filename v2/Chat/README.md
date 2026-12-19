# Chatbefehle und lokale Vorschau

## Neustart und Zuschauerzeit

Jede neue Twitch-ID erhält einmalig 1.000 Eierpaste. Das gilt bei der ersten Anlage durch Chat, Administration oder Watchtime-Import. Persönliche Kibble-Einstellungen, Guthaben und Tiere aus v1 werden nicht importiert. Ohne eigene Auswahl gilt `basic`. Der erste Watchtime-Wert ist der Ausgangspunkt. Je 60 danach gutgeschriebene Live-Minuten gibt es 20 Eierpaste, auch über mehrere Sitzungen hinweg. Unter „Regeneration“ lässt sich die Menge ändern oder mit 0 deaktivieren.

## Sammlung und Fortschritt

Für die Auswahl gelten die eigene ID, ein eindeutiger Name oder eine eindeutige Spezies. Bei mehrteiligen Arten Leerzeichen durch Unterstriche ersetzen. Vollständig gesunde Favoriten erhalten bei automatischer Auswahl Vorrang. Sonst bleibt die bisherige Gewichtung aktiv. Tote Dinos sind ausgeschlossen. Beim Verschenken bleiben Name und Level erhalten, die Favoritenmarkierung entfällt.

Das Dossier behält einmal besessene Arten einschließlich Geschenken. Jede Art zählt einmal und auf jeder ihrer Katalogkarten. Beim Upgrade zählen die vorhandenen Dinos. Die sechs Erfolge markieren erste Zähmung, Fleischgewinn bei einer Jagd, Arena- und Bosssieg, Besitz eines Dinos mit Zusatzlevel und bestätigte Schenkung. Ereignisse vor dem Upgrade lassen sich nur aus dem aktuellen Bestand ableiten.

Für alle acht Attribute gilt Grundwert plus Wildzuwachs je Zähmlevel plus zahmer Zuwachs je Zusatzlevel. Beim Aufstieg bleibt der relative Lebensanteil erhalten.

## Kampfsimulator

Unter „Chatbefehle“ öffnet „Kampfsimulator“ einen lokalen Vergleich. Jedes Team besteht aus einer Spezies mit einheitlichen Werten. Die Simulation verwendet die aktuellen Eingaben einschließlich ungespeicherter Regeln. Sie vergibt keine Belohnungen und verändert keine Spieler.

Wähle 1 bis 1.000 Kämpfe je Team. Der gleiche Zufallsstartwert macht Vergleiche bei unveränderten Einstellungen wiederholbar. Die Boss-HP hängen von der Spielerzahl ab. Der Basisschaden zeigt die Summe vor Kampfeffekten. Für die Siegquote zählen die vollständigen Kämpfe mit Fähigkeiten, Ausweichen und kritischen Treffern.

Die Befehlslogik ist unabhängig von der Twitch-Verbindung implementiert. `DinoTame.Twitch` enthält den EventSub-Empfänger und den Helix-Chatversand; die Verbindung bleibt standardmäßig deaktiviert. Das erlaubt die weitere Programmierung mit lokalen Daten; echte Anmeldung und der gemeinsame Test mit Streamer.bot auf dem anderen PC folgen am Ende.

## Gemeinsame Jagd und Zähmung

Pro Begegnung gilt die erste erfolgreiche Wahl. Bei `!kill` beträgt die Chance auf Standardmunition 75 %, bei `!tame` 25 %. Sonst gibt es Betäubungsmunition. Waffe und Qualität werden zufällig bestimmt. Nur Zähmer erhalten bei Betäubung einen Zähmversuch. Bei Tötung zählt der tatsächliche Schaden aller Teilnehmer. Höchster Schaden und letzter Treffer erscheinen im Chat. Bei Gleichstand entscheidet die Reihenfolge der Teilnahme.

Unter „Chatbefehle verwalten“ gelten die Jagdeinstellungen ab der nächsten Begegnung. Vorgeschlagen sind 1 Eierpaste pro Jagd und 1 Fleisch je angefangene 250 Wild-HP. Der Anteil entspricht dem verursachten Schaden. Übrige ganze Stücke gehen an die größten Nachkommareste. Die letzte Auswertung pro Kanal speichert Schaden, Torpor und Fleisch je Twitch-ID. Bei vollem Fleischbestand verfällt der Überhang.

Standardmäßig startet bei aktiver Twitch-Verbindung alle 15 bis 30 Minuten ein zufälliger Spawn, sofern der Kanal live und die Teilnahme live freigegeben ist. Der Timer beginnt nach einem vollständigen Neuaufbau der Verbindung erneut. Dino und Level (5 bis 150 in Fünferschritten) werden zufällig ausgewählt. Die Chatmeldung nennt den Teilnahmebefehl. Ohne Argument verwendet `!tame` die persönliche Vorgabe, anfangs `basic`. Mit `!setkibble simple` wählt man dauerhaft eine Sorte. `!setkibble` allein setzt sie auf `basic` zurück. Eine direkte Angabe wie `!tame regular` gilt nur einmal. Die Auswahl wird in v2 unter der Twitch-ID gespeichert. Alte Streamer.bot-Vorgaben werden nicht importiert.

Nach 90 Sekunden schließt die Teilnahme. Maßgeblich ist die Verarbeitung auf dem Server. Die Frist bleibt bei Neustarts erhalten. Die Auswertung erfolgt auch nach Streamende oder bei unterbrochener Verbindung nach dem Wiederverbinden. Im Chat erscheint das Ergebnis.

Unter „Chatbefehle verwalten“ aktiviert „Zähmrunden manuell starten und auswerten“ die beiden Steuerbefehle. Eine bereits laufende automatische Runde behält ihre Frist. Beim Wechsel zur Automatik erhält eine offene manuelle Runde eine Frist von 90 Sekunden.

## Kooperative Bosskämpfe

Der Twitch-Verarbeiter prüft nach zufällig 600 bis 5.000 Sekunden den Live-Status. Bei freier Arena außerhalb der Pause startet mit 25 % Wahrscheinlichkeit eine zufällige der 45 Bossgruppen. Andernfalls kündigt der Chat die verfügbare PvP-Arena an. Ein vollständiger Neuaufbau der Verbindung startet den Timer neu. Bereits offene Anmeldungen bleiben in SQLite erhalten.

Während eines Bossfensters meldet jedes `!arena` einen weiteren eigenen kampffähigen Dino an. Eine ID ist optional. Standardmäßig sind drei unterschiedliche Dinos pro Spieler und 20 insgesamt erlaubt. Jeder kostet 10 Eierpaste. Nach 120 Sekunden startet der Kampf auch mit einem einzelnen Teilnehmer. Ungültig gewordene Anmeldungen werden erstattet. Die übrigen Einsätze sind verbraucht.

Das Bossleben skaliert mit der Zahl unterschiedlicher Spieler nach den beim Öffnen gespeicherten Spielregeln. Der Schaden bleibt unabhängig von der Gruppengröße. Nach spätestens 10.000 Runden gewinnt die Bossgruppe, falls noch Gegner leben.

### Bossfähigkeiten

Unter „Chatbefehle verwalten“ lassen sich die zwölf Fähigkeiten einzeln aufklappen. Die Prüfung beginnt in Runde 1 und wiederholt sich im gewählten Intervall. Sie greift nur bei oder unter der eingestellten Restlebensgrenze. 0 % Chance deaktiviert die Fähigkeit. Alle Werte sind vorläufig.

| Gegner | Chance | Intervall / Dauer in Runden | Wirkung |
|---|---:|---:|---|
| Broodmother Lysrix | 50 % | 4 / 3 | Beschwört nach Treffer eine angreifbare Spinne mit 0,5 % der maximalen Boss-HP und 25 % des Grundschadens |
| Dragon | 40 % | 3 / 3 | Brand nach Treffer, 20 % Grundschaden je Runde |
| Megapithecus | 25 % | 3 / 1 | Ziel setzt nach Treffer aus |
| Overseer | 100 % | 1 / 1 | 50 % weniger Schaden bei lebender Defense Unit |
| Attack Drone | 100 % | 1 / 1 | Greift den Dino mit dem geringsten prozentualen Restleben an |
| Hati und Sköll | je 100 % | 1 / 1 | Nach Tod des Partners ab der nächsten Runde 50 % mehr Schaden, getrennt einstellbar |
| Steinbjörn | 100 % | 1 / 1 | 25 % weniger Schaden |
| Beyla | 40 % | 3 / 4 | Gift nach Treffer, 15 % Grundschaden je Runde |
| Forest Titan | 50 % | 5 / 1 | Ab 60 % Restleben 1 % des maximalen Lebens regenerieren |
| Ice Titan | 30 % | 4 / 2 | Ziel friert nach Treffer ein und setzt aus |
| King Titan | 100 % | 1 / 1 | Ab 30 % Restleben 50 % mehr Schaden |

Passive Effekte werden am Rundenanfang geprüft. Brand, Gift und Kontrollwirkungen greifen ab der Folgerunde. Erneute Auslösung desselben Schadenseffekts vom selben Gegner auf dasselbe Ziel erneuert die Dauer. Spinnen greifen ab der Folgerunde an und verschwinden mit Ablauf der Dauer oder beim Sieg über die Bossgruppe. Die Einstellungen gelten beim Auswerten des Kampfes.

Für einen Teamsieg erhält jeder teilnehmende Dino einschließlich ausgeschiedener Kämpfer die XP der [Schwierigkeitsstufe](Bossvergleich.md). Bei Niederlage bleiben die XP erhalten. Die Bosschance und alle fünf Prämien sind unter „Chatbefehle verwalten“ einstellbar. Kritische Treffer und XP verwenden die Werte bei Kampfbeginn.

| Stufe | Rang | Standard-XP je Dino | Bisheriges Feld |
|---|---|---:|---|
| I · Leicht | 1–15 | 150 | Miniboss |
| II · Normal | 16–27 | 300 | Gamma |
| III · Schwer | 28–34 | 600 | Beta |
| IV · Extrem | 35–41 | 1.200 | Alpha |
| V · Legendär | 42–45 | 2.400 | neu |

Eigene Werte aus den vier bisherigen Feldern werden übernommen. Die Zuordnung folgt dem Rang der Bossgruppe. Beispielsweise liegt King Titan Gamma auf Rang 41 und vergibt standardmäßig 1.200 XP.

## PvP-Arena

Die erste gültige Anmeldung mit `!arena` öffnet 120 Sekunden lang die Arena. Eine eigene Dino-ID ist optional. Ohne ID gilt die gewichtete Auswahl wie im Duell. Pro Spieler darf ein lebender Dino teilnehmen. Der Einsatz von 10 Eierpaste wird direkt abgebucht. Die Vorschau simuliert die Anmeldung ohne Abbuchung.

Nach Fristablauf prüft der Server Besitz und Kampffähigkeit erneut. Ungültig gewordene Anmeldungen werden erstattet. Bei weniger als zwei verbleibenden Teilnehmern bekommen alle ihren Einsatz zurück. Rückzahlungen sind auf den maximal speicherbaren Bestand begrenzt. Die Auswertung läuft am aktiven Twitch-Verarbeiter und holt nach einer Unterbrechung eine fällige Runde nach.

Die Reihenfolge wird jede Runde neu gemischt. Jeder noch lebende Dino greift einen zufälligen Gegner an. Ausgeschiedene Dinos bleiben mit 0 % Leben in der Sammlung. Der Sieger erhält alle gültigen Einsätze und 50 XP plus 25 XP pro Gegner. Verlierer verlieren bis zu 20 XP im aktuellen Level. Nach 10.000 Runden ohne Sieger entfallen Kampfänderungen und die Einsätze werden erstattet.

Einsatz, Anmeldezeit, Pause (300 Sekunden) und XP sind in WPF unter „Chatbefehle verwalten“ einstellbar. Diese Werte gelten ab der nächsten Arena. Kritische Treffer verwenden die gemeinsamen PvP-Werte zum Kampfzeitpunkt. Außerhalb von Bossfenstern und Pausen kann die erste Anmeldung weiterhin direkt eine PvP-Arena öffnen.

## PvP-Duelle

Mit `!fight @ben` forderst du einen registrierten Spieler heraus. Pro Kanal ist eine Anfrage gleichzeitig offen. Nur Ben kann innerhalb von 30 Sekunden mit `!accept` annehmen oder mit `!reject` ablehnen. Mit `!fight @ben abcdef12` und `!accept abcdef12` wählt jeder seinen eigenen lebenden Dino über dessen eindeutige ID aus. Ohne ID zählt ein gesunder Dino bei der Zufallsauswahl zehnmal so stark wie ein verletzter. Die Spezies benötigt passende Lebens- und Schadenswerte im Katalog.

Beide greifen gleichzeitig an. Ausweichen und Zusatzangriffe nutzen dieselben Formeln wie in Arena und Bosskampf. Der Katalog liefert Grundwerte, Wildzuwachs je Zähmlevel und zahmen Zuwachs je Erfahrungslevel. In der Chatverwaltung sind Krit-Chance (25 %), Schadensfaktor (3), Sieg-XP (50) und XP-Abzug (15) einstellbar. Bei gleichzeitigem Tod oder nach 10.000 ergebnislosen Runden gibt es keine XP-Änderung. Verletzungen bleiben erhalten. Tote Dinos bleiben in der Sammlung und können über Zuschauerzeit wiederbelebt werden.

Für das Ausweichen wird die aktuelle Geschwindigkeit mit (1 + halber Geschwindigkeitszuwachs je Erfahrungslevel) multipliziert. Dieser Faktor unterscheidet Arten mit gleichem Grundtempo bereits ohne Zusatzlevel. Die Chance beträgt 25 % × gewichtetes Tempo / (gewichtetes Tempo + 200).

Die Chance auf einen zusätzlichen Angriff beträgt 35 % × Ausdauer² / (Ausdauer² + 2500²). Bei 2.500 Ausdauer sind das 17,5 %.

## Geschenke

Mit `!gift paste @ben 25` oder `!gift dino @ben abcdef12` bereitest du ein Geschenk vor. Verwende den eindeutigen registrierten Login und für Dinos eine vollständige ID oder ein eindeutiges Präfix mit mindestens acht Zeichen. Prüfe Login, Twitch-ID und Geschenk in der Antwort. Als Absender bestätigst du innerhalb von 60 Sekunden mit `!confirm` oder brichst mit `!cancel` ab. Pro Kanal und Absender kann nur ein Geschenk offen sein.

Die Anfrage reserviert keine Ressourcen. Beim Bestätigen prüft der Server die Freigaben, die Zuordnung des Logins zur gespeicherten Twitch-ID sowie Bestand und Eigentum erneut. Beide Spielerstände ändern sich gemeinsam. Dinos behalten ihre ID und Werte. Bei älteren Dinos gilt der Besitzer zum Zeitpunkt des Datenbankupgrades als ursprünglicher Zähmer. Die WPF-Vorschau legt keine Anfrage an und kann ein tatsächlich offenes Geschenk simulieren.

## Standardbefehle

| Befehl | Verhalten | Offline erlaubt |
| --- | --- | --- |
| `!dinostart` | Leere Sammlung, einmalig 1.000 Eierpaste und 0 Fleisch. Bestehende Konten behalten ihre Bestände. | Ja |
| `!dinos [Seite]` | Drei eigene Dinos pro Seite mit Namen, Favoritenstern, Level und ID anzeigen. | Ja |
| `!dino <ID>` | Leben, Level, XP und acht artspezifische Attribute anzeigen. | Ja |
| `!fleisch` | Eigenen Fleischbestand anzeigen. | Ja |
| `!eierpaste` | Eigenen Eierpastebestand anzeigen. | Ja |
| `!favorite Rex` oder `!fav Rex` | Markiert einen eigenen Dino. | Ja |
| `!unfav Ruby` oder `!unfavorite Ruby` | Entfernt die Markierung. | Ja |
| `!favs [Seite]` oder `!favorites` | Listet Favoriten. | Ja |
| `!rename Rex Ruby` | Vergibt einen Namen mit bis zu 24 Zeichen. Ein Minus löscht den Namen. | Ja |
| `!release ID1 ID2` | Bereitet das endgültige Freilassen von einem bis fünf Dinos vor. Bestätigung innerhalb von 60 Sekunden erforderlich. | Ja |
| `!dossier [Karte] [Seite]` | Zeigt dauerhaft entdeckte Arten, etwa mit `!dossier The Island`. | Ja |
| `!erfolge` | Zeigt die sechs Erfolge an. | Ja |
| `!setkibble [Sorte]` | Speichert die persönliche Sorte. Ohne Angabe gilt wieder basic. | Ja |
| `!watchtime` | Übernommenen Streamer.bot-Stand in Minuten anzeigen. | Ja |
| `!fuettern <ID> <Anzahl>` | Eigenen lebenden Dino heilen; nur tatsächlich benötigtes Fleisch verbrauchen. | Nein |
| `!dinohilfe` | Aktivierte und für die eigene Rolle/Phase erlaubte Befehle auflisten. | Ja |
| `!wild Rex 50` | Nur im manuellen Modus ab Moderator eine Runde starten. | Nein |
| `!tame simple` | Einmal pro Runde teilnehmen und den Einsatz sofort bezahlen. | Nein |
| `!arena [Dino-ID]` | Einen eigenen Dino für die Arena anmelden. | Nein |
| `!fight @Login [Dino-ID]` | Spieler herausfordern. | Nein |
| `!accept [Dino-ID]` | Duell annehmen. | Nein |
| `!reject` | Duell ablehnen. | Ja |
| `!kill` | Mit zufälliger Waffe am selben Wild-Dino auf die Jagd gehen. | Nein |
| `!gift paste @Login Menge` oder `!gift dino @Login ID` | Geschenk vorbereiten. | Ja |
| `!confirm` | Geschenk oder Freilassen bestätigen. | Ja |
| `!cancel` | Geschenk oder Freilassen abbrechen. | Ja |
| `!auswerten` | Nur im manuellen Modus ab Moderator die Runde abschließen. | Ja |

Pro Kanal bleibt eine Runde bis zur Auswertung gespeichert. Der Katalog stammt aus `Maps/Dino2025-12-02.json`. Kibble kostet je Versuch 1 (basic), 10 (simple), 25 (regular), 50 (superior), 100 (exceptional) oder 220 (extraordinary) Eierpaste. Auch bei Misserfolg bleibt der Einsatz verbraucht. Die Gruppe betäubt den Dino gemeinsam mit zufällig zugewiesenen Waffen. Danach entscheidet die individuelle Fütterung über Erfolg und bis zu 50 % Levelbonus. Mehrere Dinos derselben Spezies sind erlaubt.

Die WPF-Vorschau liest die gespeicherte Runde. Ein simulierter Start eröffnet keine Runde. Eine simulierte Auswertung würfelt keine Ergebnisse aus. Die Live-Antwort nennt die Anzahl der Erfolge. Die eigene Sammlung ist über `!dinos` abrufbar.

IDs können vollständig oder als eindeutiges Hex-Präfix mit mindestens acht Zeichen angegeben werden. Mehrdeutige Präfixe werden abgewiesen. Die Sammlung erweitert ihre ID-Anzeige bei Bedarf, damit die ausgegebenen IDs eindeutig sind. Ein fremder Dino kann nicht gefüttert werden. `!heal` ist ein Alias von `!fuettern`. Aliase teilen Freigaben und Pausen mit dem zugehörigen Befehl. In WPF explizit vergebene Auslöser haben Vorrang.

## Vergleich der Jagdregeln

Bei reiner Jagd hat jede Waffe ihre volle Haltbarkeit. Sobald ein Zähmer teilnimmt, wird die Haltbarkeit wie bisher durch die Gruppengröße geteilt. Für neue Einstellungen kostet eine Teilnahme 1 Eierpaste. Pro angefangene 250 Wild-HP entsteht ein Stück Fleisch. Bestehende Werte bleiben gespeichert.

`dotnet run --project v2/DinoTame.Tests -c Release -- --hunt` führt pro Größe 5.000 reine Jagden mit zufälligen Katalogtieren auf Level 5 bis 150 aus. Bei fünf Teilnehmern entsprechen 3,48 Fleisch im Mittel bis zu 17,4 Prozentpunkten Heilung pro Teilnahme. Der Durchschnitt enthält erfolglose Jagden.

| Jäger | Erlegt vorher | Erlegt neu | Fleisch je Teilnahme vorher | Fleisch je Teilnahme neu |
|---:|---:|---:|---:|---:|
| 1 | 2.172 | 2.172 | 16,46 | 6,71 |
| 3 | 1.993 | 2.732 | 4,61 | 4,72 |
| 5 | 1.847 | 2.751 | 2,43 | 3,48 |
| 10 | 1.850 | 2.771 | 1,25 | 2,10 |

Pro Befehl lassen sich `trigger`, `enabled`, `allowLive`, `allowOffline`, `minimumRole` und `cooldownSeconds` ändern. Rollen steigen von `Viewer` über `Subscriber` und `Moderator` bis `Broadcaster`; höhere Rollen erfüllen niedrigere Mindestrollen. Pausen gelten je Spieler und Befehl, erlaubter Bereich 0–3600 Sekunden. Vorgabe: 3 Sekunden, Registrierung 10, Füttern 5. Abgewiesene Rollen und Phasen verbrauchen keine neue Pause. Nachrichten innerhalb einer Pause bleiben ohne Antwort und Spieländerung.

## Konfiguration und Vorschau

Alle HTTP-Aufrufe in diesem Abschnitt benötigen den Administrationsschlüssel; der Streamer.bot-Importschlüssel reicht nicht aus.

`GET /chat/settings` liefert `revision` und `rules`. `rules.channelId` ist die numerische Twitch-Kanal-ID als Zeichenfolge, nicht der Kanalname. Ein leerer Wert deaktiviert die echte Verarbeitung. `rules.commands` enthält jeden der 27 `GameCommand`-Werte genau einmal. Eine Einstellung sieht beispielsweise so aus:

```json
{
  "command": "Feed",
  "trigger": "!fuettern",
  "enabled": true,
  "allowLive": true,
  "allowOffline": false,
  "minimumRole": "Viewer",
  "cooldownSeconds": 5
}
```

`PUT /chat/settings` übernimmt den vollständigen Einstellungsstand nur bei passender Revision. Erfolg: `200` mit neuer Revision; veralteter Stand: `409`; ungültige oder unvollständige Einstellungen: `400`. Jede Freigabe muss ausdrücklich im JSON enthalten sein. Doppelte Auslöser, unbekannte Rollen/Befehle und unzulässige Pausen werden abgewiesen.

`POST /chat/preview` erhält vorgeschlagene `rules` und eine `message`:

```json
{
  "rules": {
    "channelId": "999",
    "commands": []
  },
  "message": {
    "messageId": "preview-example",
    "channelId": "999",
    "twitchUserId": "12345",
    "login": "spieler",
    "displayName": "Spieler",
    "text": "!fleisch",
    "isLive": true,
    "role": "Viewer"
  }
}
```

Für eine gültige Anfrage die leere Beispiel-`commands`-Liste durch die vollständige Liste aus `GET /chat/settings` ersetzen. Die vorgeschlagenen Regeln müssen nicht zuvor gespeichert werden. Die Vorschau prüft Rolle, Phase und Befehl anhand des Spielers mit dieser ID. Sie benötigt keine aktive Kanal-Lease und simuliert auch bei noch nicht konfigurierter Kanalbindung. Bestehende Pausen werden dabei nicht verbraucht oder angewendet.

Die Antwort enthält `status`, `reply` und `wouldChangePlayer`. Bei einer möglichen Registrierung oder Fütterung kann `wouldChangePlayer` wahr sein; es wird trotzdem nichts gespeichert und keine Nachricht an Twitch gesendet. Die Datenbank bleibt unverändert.

## WPF-Verwaltung

Im Hauptfenster öffnet „Chatbefehle verwalten“ die Kanal- und Befehlseinstellungen. Laden, Speichern und Vorschau benötigen den lokalen Server und den Administrationsschlüssel aus `v2/Start-Local.ps1`; Streamer.bot muss nicht laufen. Alle 27 Befehle lassen sich einzeln anpassen. Eine leere Kanal-ID lässt die tatsächliche Verarbeitung deaktiviert. Rollen werden deutsch angezeigt; höhere Rollen schließen die niedrigeren ein.

Die Eingabeprüfung erkennt ungültige Kanal-IDs, Auslöser, Pausen und doppelte Befehlsnamen. Speichern ist nur für gültige Änderungen an einem geladenen Serverstand möglich. Bei einem Revisionskonflikt bleiben die Eingaben sichtbar, bis der aktuelle Stand neu geladen wird. Neuladen und Schließen fragen vor dem Verwerfen nach. „Befehle zurücksetzen“ erhält die eingetragene Kanal-ID und setzt ausschließlich die Befehle auf ihre Vorgaben zurück; erst Speichern übernimmt diese Änderungen.

Für die Vorschau eine Twitch-Spieler-ID und Chatnachricht eingeben sowie Rolle und Live-Phase wählen. Eine vorhandene ID verwendet deren gespeicherte Ressourcen und Dinos; eine unbekannte ID erlaubt die Vorschau der Registrierung. Die Anzeige nennt die mögliche Antwort und weist auf eine hypothetische Spieländerung hin. Ungespeicherte Befehlseinstellungen werden berücksichtigt. Änderungen an Einstellungen oder Vorschau-Eingaben verwerfen die bisherige Ergebnisanzeige. Die Vorschau kann auch ohne Kanalbindung berechnet werden; sie simuliert keine Pausen und benötigt keine aktive Lease.

Build und automatisierte Modell-/Client-Prüfungen laufen lokal. Der gemeinsame Bedienungs- und Verbindungstest mit dem tatsächlichen Streamer.bot-PC bleibt für den Abschluss vorgesehen.

„Twitch-Konto“ öffnet die Anmeldung. Beim Schließen fragt die Administration den Verbindungszustand über `GET /chat/connection` ab. Ungespeicherte Eingaben bleiben erhalten.

## Twitch-Adapter und spätere Aktivierung

Der Server baut ohne `DINOTAME_TWITCH_ENABLED=1` keine Twitch-Verbindung auf. Der lokale Starter deaktiviert den Transport ausdrücklich, sofern `-EnableTwitch` nicht angegeben wurde. Selbst bei Aktivierung bleibt der Adapter ohne gültige Konfiguration bzw. ohne gespeicherte Kanal-ID inaktiv. Dafür ist kein eingehender öffentlicher Webhook und keine Portfreigabe erforderlich.

### Twitch-Konto einrichten

1. In der [Twitch-Konsole](https://dev.twitch.tv/console/apps) eine Anwendung vom Typ **Public** registrieren. Als Redirect-URI kann `http://localhost:3000` eingetragen werden. Die Geräteanmeldung braucht keinen Callback und kein Client-Secret.
2. Mit `-EnableTwitch` starten und die numerische Kanal-ID in den WPF-Chat-Einstellungen speichern.
3. „Twitch-Konto“ öffnen, Client-ID eintragen und „Bei Twitch anmelden“ wählen. Im Browser mit dem gewünschten Bot-Konto `user:read:chat` und `user:write:chat` bestätigen. Das Fenster bis zum Abschluss offen lassen. Falls der Browser nicht öffnet, den angezeigten Code auf [Twitch Activate](https://www.twitch.tv/activate) eingeben.
4. Der Server übernimmt das Konto ohne Neustart. „Lokal abmelden“ entfernt die Anmeldung auf diesem Server. Die Freigabe lässt sich zusätzlich bei Twitch unter Verbindungen widerrufen.

Der Server speichert die Token mit ASP.NET Core Data Protection geschützt in `DINOTAME_DATA/twitch.protected`, getrennt von SQLite, Sicherungen und Einstellungsprofilen. Das Dienstkonto benötigt dauerhaft Zugriff auf seinen Schlüsselbund. Bei Verlust der Schlüssel neu anmelden. Der Admin-Endpunkt `POST /chat/oauth` gibt keine Zugriffs- oder Refresh-Token aus.

Alternativ funktioniert die bisherige manuelle Konfiguration bis zur ersten gespeicherten Anmeldung oder lokalen Abmeldung. Manuelle Token haben keine automatische Erneuerung.

- `DINOTAME_TWITCH_CLIENT_ID`: registrierte Twitch-App-ID.
- `DINOTAME_TWITCH_ACCESS_TOKEN`: **User Access Token** des Kontos, das Chat lesen und Antworten senden soll, mit `user:read:chat` und `user:write:chat`. App Access Tokens werden nicht verwendet.
- `DINOTAME_TWITCH_ENABLED=1` bzw. `-EnableTwitch` beim lokalen Starter.
- Die numerische Kanal-ID in den gespeicherten WPF-Chat-Einstellungen.

Der Server prüft App-ID, Benutzer-ID, Ablauf und beide Berechtigungen bei Verbindungsaufbau und spätestens alle 45 Minuten. Bei OAuth erneuert er das Token etwa eine Minute vor Ablauf oder nach einem Autorisierungsfehler und verbindet den Chat neu. Während der kurzen Unterbrechung können Nachrichten ausfallen. Bei abgelehnter Erneuerung zeigt `login-required` an, dass eine neue Anmeldung nötig ist. Zugangsdaten gehören weder ins Repository noch in API-URLs oder Chatnachrichten.

Der Adapter abonniert `channel.chat.message` über `wss://eventsub.wss.twitch.tv`. Er prüft Abonnement, Kanal und lesendes Konto. Spieler-ID, Login, Anzeigename und Rollen stammen aus dem Twitch-Ereignis. Moderator- und Abonnenten-/Founder-Badges bestimmen die Mindestrolle; der Kanalinhaber wird über seine Benutzer-ID erkannt. Eigene Bot-Nachrichten und über Shared Chat weitergeleitete Nachrichten eines fremden Quellkanals werden ignoriert. Vor einer Befehlsausführung fragt die API den Live-Status des Kanals ab. Scheitert diese Abfrage, wird keine Spielaktion ausgeführt.

Der Empfang läuft unabhängig von der Verarbeitung, damit langsame API-Aufrufe keine Keepalives blockieren. Die Warteschlange umfasst höchstens 100 Befehlsnachrichten; neue Nachrichten bei voller Queue sowie über 15 Sekunden alte Nachrichten werden ohne Ausführung verworfen. Ein Verbindungswechsel auf Twitch-Anweisung liest den alten Socket bis zur Begrüßung des neuen weiter und übernimmt die bestehenden Abonnements. Nach echtem Verbindungsabbruch wird mit Wartezeit neu verbunden und abonniert; Twitch liefert Ereignisse aus der Unterbrechung nicht nach. Die Kanal-Lease wird etwa alle fünf Sekunden verlängert. Eine geänderte Kanalbindung beendet die alte Sitzung und verwirft deren wartende Nachrichten.

Antwortversuche werden für dieses Konto über Sitzungs- und Kanalwechsel hinweg um mindestens 1,7 Sekunden getrennt. Das ist für einen einzelnen DinoTame-Verarbeiter konservativ begrenzt; weitere Programme mit demselben Twitch-Konto teilen dessen Limits. HTTP 429 berücksichtigt den Twitch-Reset-Zeitpunkt. Eine von Twitch verworfene Antwort wird als solche behandelt. Bei einem User Access Token können Antworten in Shared-Chat-Sitzungen auch in den verbundenen Chats erscheinen; die API bietet bei diesem Tokentyp keine Beschränkung über `for_source_only`.

Spieländerungen werden vor dem Versand atomar gespeichert. Geht die Versandantwort verloren oder beendet sich der Server nach der Spielaktion, wird weder die Aktion noch die Chatantwort automatisch wiederholt. Dadurch gibt es keine doppelte Fütterung; eine Antwort kann fehlen. Eine garantierte Chat-Zustellung ist damit nicht zugesichert. Logs und Status enthalten nur feste Zustands-/Fehlercodes, keine Tokens, API-Antwortkörper oder Chattexte.

Grundlagen: [EventSub-Verbindungen und Wiederverbindung](https://dev.twitch.tv/docs/eventsub/handling-websocket-events/), [Chat-Ereignis und Berechtigungen](https://dev.twitch.tv/docs/eventsub/reference/chat/#channel-chat-message), [Chatversand](https://dev.twitch.tv/docs/api/reference/chat/#send-chat-message), [Tokenprüfung](https://dev.twitch.tv/docs/authentication/validate-tokens/), [Versandgrenzen](https://dev.twitch.tv/docs/chat/#rate-limits).

## Schnittstelle für den Twitch-Transport

`ChatCommandStore.TryAcquire(channelId, ownerId)` erwirbt oder verlängert eine Kanal-Lease für 30 Sekunden. Der Adapter verwendet eine neue Besitzer-GUID je Lauf, verlängert rechtzeitig und beendet die Verarbeitung bei Lease-Verlust. `Release` wirkt nur für den passenden Besitzer. Eine abgelaufene Lease kann ein anderer Verarbeiter übernehmen.

`Process(message, ownerId)` prüft Lease und konfigurierte Kanalbindung innerhalb derselben Datenbanktransaktion wie die Spieländerung. Eine doppelte Nachrichten-ID pro Kanal liefert `duplicate` ohne Antwort oder weitere Spieländerung. Unbekannte, deaktivierte, abgewiesene und durch Pausen gesperrte Spielbefehle werden ebenfalls berücksichtigt, damit eine spätere Wiederholung nicht nachträglich ausgeführt wird. Gewöhnlicher Chat außerhalb des `!`-Präfixes wird ignoriert.

Kanal-ID, Absender-ID, Identitätsangaben, Rolle und Live-Status müssen aus dem verifizierten Transport kommen. Chattext darf diese Angaben nicht setzen. Deshalb gibt es keine öffentliche HTTP-Schnittstelle zum Ausführen beliebig konstruierter Chatnachrichten und keine HTTP-Schnittstelle zum Übernehmen einer Lease. Die nur für Administratoren zugängliche Vorschau führt keine realen Befehle aus.

Fütterung, Ressourcen, Revision, Pausenstand und Nachrichtenmarkierung werden gemeinsam gespeichert oder vollständig zurückgesetzt. Auch gleichzeitig eintreffende Befehle können denselben Fleischbestand nicht mehrfach ausgeben. Die SQLite-Markierung verhindert doppelte Befehlsausführung. Der aktuelle Adapter versucht eine zurückgegebene Chatantwort einmal zu senden und wiederholt sie bei unklarem Ausgang nicht automatisch.
