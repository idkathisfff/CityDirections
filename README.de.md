<img align="right" src="docs/images/icon.png" width="112" alt="City Directions">

# City Directions

**Kostenloser Routenplaner für Cities: Skylines II**<br>
Windows · Öffentliche Beta 0.9.2 · Getestet mit der Steam-Version 1.7.0f1

> **🌐 In 5 Sprachen verfügbar**<br>
> [English](README.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md) · [日本語](README.ja.md) · **Deutsch**<br>
> Die Oberfläche übernimmt automatisch die Sprache des Spiels. Für andere Sprachen wird Englisch verwendet.

Reicht eine neue Fußgängerbrücke, damit auch die Bewohner des nächsten Häuserblocks in zehn Minuten am Bahnhof sind? Erreichen die Pendler ihren Bus noch, wenn der Zug Verspätung hat? Wählen Sie zwei Orte in Ihrer Stadt und verfolgen Sie, auf welchem Abschnitt die meiste Zeit vergeht.

[Spielanleitung (Englisch)](docs/guide.md) · [Selbst kompilieren (Englisch)](docs/build.md) · [Tests und Einschränkungen (Englisch)](docs/verification.md) · [Änderungsprotokoll (Englisch)](CHANGELOG.md)

![Dieselbe Wegbeschreibung in den vier neu unterstützten Sprachen](docs/images/05-languages.jpg)

## In der eigenen Stadt ausprobieren

1. Klicken Sie oben links neben den Infoansichten auf das **Symbol mit Route und Zielmarkierung**. Ein weiterer Klick blendet den Routenplaner aus oder wieder ein. Als Start und Ziel können Sie Straßen, Gebäude oder Bahnsteige wählen.
2. Wechseln Sie zwischen **Auto**, **ÖPNV**, **Zu Fuß** und **Rad**. Wählen Sie eine Route und folgen Sie dem Verlauf auf den Straßen der Stadt. In der vergrößerten Übersicht können Sie die Karte verschieben und zoomen.
3. Unter **Warum diese Route?** vergleichen Sie Wege und Zeiten. Speichern Sie vor einem Umbau die gewünschten Fahrten. Mit **Gespeichert → Alle prüfen** lassen sich dieselben Verbindungen anschließend neu berechnen. Bis zu zehn Fahrten und zwanzig Orte bleiben gespeichert, bis Sie die Stadt verlassen oder einen Spielstand laden.

![Routenauswahl und interaktive Karte in einer mitgelieferten Stadt](docs/images/01-routes.jpg)

## Nur eine Variante installieren

**Paradox Mods** · Suchen Sie im Mod-Browser des Spiels nach [City Directions](https://mods.paradoxplaza.com/mods/174610/Windows), fügen Sie die Mod Ihrem aktiven Playset hinzu und starten Sie das Spiel neu. Bei einer früheren manuellen Installation schließen Sie zuerst das Spiel und verschieben den Ordner CityDirections aus dem Mods-Verzeichnis.

**GitHub** · Laden Sie unter Releases die Datei **CityDirections-v0.9.2.zip** herunter. Die automatisch erzeugten Quellcodearchive sind für die Entwicklung gedacht. Schließen Sie das Spiel und entpacken Sie den vollständigen Ordner CityDirections aus der ZIP-Datei in das folgende Verzeichnis.

~~~text
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods
~~~

Diese drei Dateien müssen im selben Ordner liegen.

~~~text
Mods/
  CityDirections/
    CityDirections.dll
    CityDirections.mjs
    CityDirections.css
~~~

Aktivieren Sie Code-Mods, starten Sie das Spiel und laden Sie eine Stadt. Zur Deinstallation kündigen Sie das Abonnement. Bei manueller Installation verschieben Sie den Ordner bei geschlossenem Spiel aus dem Mods-Verzeichnis. Ihre Spielstände können bleiben, wo sie sind.

## Drei Ideen für die Stadtplanung

### Einen Anschluss prüfen

Öffnen Sie bei einer ÖPNV-Fahrt **Abfahrt & Umstieg**. Folgen Sie dem Fußweg zwischen den Bahnsteigen, vergleichen Sie die Abfahrten und prüfen Sie, wie viel später Sie nach einem verpassten Anschluss ankommen. **Später los** und **Ankunft bis** rechnen in Simulationsminuten ab dem Zeitpunkt der Abfrage.

![Umstieg vom Zug zum Bus mit Fußweg und Abfahrtstafel](docs/images/02-connections.jpg)

### Das Einzugsgebiet einer Station ermitteln

Öffnen Sie **Ebenen → Schienennetz**. Wählen Sie eine Station und anschließend **Details → Fußwege**. Legen Sie die Gehrichtung und ein Zeitlimit von 5, 10 oder 15 Minuten fest. Klicken Sie auf ein geprüftes Gebäude, um den tatsächlichen Fußweg zu sehen. Pro Abfrage werden bis zu 2.048 Gebäude in der Umgebung geprüft. Unbestätigte Ergebnisse sind gesondert markiert.

![Gebäude im Umfeld eines Bahnhofs nach Gehzeit gruppiert](docs/images/03-walking.jpg)

### Eine Route anpassen

In den **Routenoptionen** können Sie einen Durchfahrtspunkt verschieben, bis zu drei Zwischenziele anordnen oder mit dem Auto zu einem Parkplatz fahren und von dort zu Fuß oder mit dem ÖPNV weiterreisen. In den ÖPNV-Einstellungen lassen sich Fußwege und Umstiege begrenzen, Verkehrsmittel auswählen oder eine einzelne Linie ausschließen.

![Autofahrt mit drei Zwischenzielen und unterschiedlichen Aufenthaltszeiten](docs/images/04-stops.jpg)

*Die Bilder zeigen die Oberfläche mit Daten aus einer mitgelieferten Stadt und einer Beispielroute. Sie enthalten keine privaten Spielstände.*

## Vor dem Spielen

- Die Hauptanzeige orientiert sich an gewohnten Reisezeiten. Für die Anschlussprüfung zählt die unter **Simulation** angezeigte Zeit. Verkehr, Fahrzeuge, Auslastung und Wartezeiten können sich ändern. Freie Parkplätze und Gebühren lassen sich nicht überprüfen.
- Die Stadtkamera lässt sich standardmäßig **dreimal so weit** herauszoomen, auch bei geschlossenem Routenplaner. Falls eine andere Mod die Kamera steuert, wählen Sie im Lupenmenü **Standard**.
- **Fehler beim Beenden des Spiels.** Bei Tests mit der mitgelieferten Stadt meldete Windows auch bei deaktivierten Mods den Fehler `0xC0000005`. Der mit City Directions 0.9.2 erstellte Testspielstand ließ sich ohne die Mod problemlos laden. Die Ursache des Fehlers beim Beenden ist noch ungeklärt. [Testergebnisse](docs/verification.md#shutdown-and-save-checks)
- Die Mod liest die lokale Simulation. Sie erhebt keine Nutzungsstatistiken, nutzt keinen externen Kartendienst und schreibt keine eigenen Daten in den Spielstand. Fensteranordnung und Kameraeinstellungen können lokal gespeichert bleiben.

## Rückmeldungen

Fehlerberichte und Vorschläge sind unter Issues willkommen. Geben Sie bitte die Versionen von Spiel und Mod, das Verkehrsmittel und die Schritte zur Reproduktion an. Entfernen Sie persönliche Angaben aus Bildern und Protokollauszügen.

City Directions ist ein inoffizielles Freizeitprojekt und unabhängig von Paradox Interactive und dem Entwicklerstudio des Spiels. KI wurde bei Programmierung, Tests, Dokumentation, Übersetzung und Veröffentlichungsgrafiken eingesetzt. Die Mod kann kostenlos gespielt werden. Der Quellcode ist zur Einsicht veröffentlicht. Es gelten die [Hinweise zu Nutzung und Rechten](NOTICE.md).
