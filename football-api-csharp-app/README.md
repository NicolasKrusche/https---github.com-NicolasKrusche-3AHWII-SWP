# Football Control Center in C#

Interaktive ASP.NET-Core-Web-App fuer Fussballspiele. Das Backend ist in C# geschrieben und kombiniert mehrere oeffentliche APIs aus der Public-APIs-Liste.

## Start

```powershell
dotnet run --no-launch-profile --urls http://localhost:5175
```

Danach im Browser oeffnen:

```text
http://localhost:5175
```

## Verwendete APIs

- OpenLigaDB: deutsche Ligen, Spieltage, Ergebnisse, Tore und Tabellen
- TheSportsDB: internationale Spiele und Medien/Teamlogos

Die Football-Standings-API aus der Liste wurde getestet, die veroeffentlichten Hosts waren aber nicht erreichbar. Darum nutzt die App fuer Tabellen OpenLigaDB.

## Funktionen

- Tabs fuer Deutschland, International, Tabelle und Favoriten
- Liga-Auswahl fuer Bundesliga, 2. Bundesliga, 3. Liga, DFB-Pokal und Champions League
- Saison-Auswahl und Spieltag-Slider
- Live-Suche nach Team, Liga, Spieltag oder Stadion
- Favoriten werden lokal im Browser gespeichert
- Detaildialog mit Torverlauf, Ergebnis, Anstosszeit und Stadion
- Tabellenansicht mit Punkten, Spielen und Tordifferenz
- C#-API-Endpunkte mit 5-Minuten-Cache
