# OpenFlights airlines: the airline by its ICAO designator (built in 0.17)

The airline a plane flies for, from the first three letters of its callsign (DLH4AB: Lufthansa), kept on the board as a table:
no server is asked. OWLOS Flight Radar shows it in the picked plane's panel (issue #14, 2026-12-02).

How sure: [measured] on the file as fetched 2026-12-02 and in the PC preview and the site's twin; not yet seen on a board.

## The source

- `https://raw.githubusercontent.com/jpatokal/openflights/master/data/airlines.dat`, 397 KB, 6162 lines. Open Database
  License 1.0: credit OpenFlights, and a table made from it (`core/airlines.c`) is under the ODbL too, said in its header.
- CSV without a header: id, name, alias, IATA, ICAO, callsign (the radio word), country, active (Y or N). Fields in double
  quotes, `\N` for none.
- `tools/AirlineBake` (C#, .NET 8): `dotnet run -- airlines.dat ../../core` writes `airlines.h` and `airlines.c`.

## What was found [measured]

- 1033 lines are active with a three-letter ICAO code. The flag is not to be trusted alone: FedEx (FDX), UPS, DHL (DHK),
  Cargolux (CLX) are marked not flying; TUI is Tuninter there (it is TUIfly), TOM Thomsonfly (TUI Airways), TVS Travel Service
  (Smartwings), TGW Tiger Airways (Scoot), LAN and TAM the names before LATAM. 14 such codes are set by hand in the tool.
  Taking the inactive lines too would bring wrong names: codes are given again to new airlines (OWL, the demo sky's own,
  would read Miami Valley Aviation).
- 8 codes are on two active lines. The first line is the right one in every case seen (SWR Swiss, not Swissair; RNA Nepal
  Airlines, not Royal Nepal Airlines; JAL Japan Airlines); the newest id was wrong in two of them.
- Country is "Russia", "Russian Federation" or a broken "Russia]]": 66 active airlines left out, as nothing Russian goes into
  this project; the tool also leaves out the Russian airlines' own codes whatever country a line gives them, and stops if
  one gets into the table. Checked by hand too: no Russian code in the 966 [measured].
- English letters only, the owner's word: accents and strokes come off (AEROMEXICO, CUBANA DE AVIACION, WIDEROE, as that
  airline writes itself, not WIDEROEE), joined letters are written out. 10 names had such letters; the one in Cyrillic is
  left out. The table is plain ASCII.
- After that: 966 airlines, 15 KB of names in capitals, about 20 KB of flash with the codes and offsets.
- Names run to 50 letters; cut at 32 bytes at a word in the table, and again at a word to the panel's width when drawn
  (SWISS INTERNATIONAL AIR LINES: SWISS on the 2.8", whole on the 5").

## The callsign

- An airline's callsign is its three letters and a flight number that starts with a digit: DLH4AB, EZY12AB, RYR1BW.
- A registration flown as the callsign has a letter fourth (DEABC, OKABC, GABCD), and a US N-number a digit second: neither is
  looked up. A designator the table does not have shows nothing, never a guess.

## The other source, not taken

VRS standing data (`vradarserver/standing-data`, `airlines/schema-01/airlines.csv`, 177 KB, CC0, kept up to date by its users,
last change 2026-09-28): Code, Name, ICAO, IATA and two flight-number patterns. Fresher and with no share-alike, but it has no
country column, so the Russian airlines would have to be left out by a list of codes. See also
[vrs-standing-data.md](vrs-standing-data.md) for its routes.

## In a web page too (Flight Radar's site, 2026-12-17)

The board's table as JSON for the page's plane card: `AirlineBake --json <core folder> <site/map/airlines.json>` reads
the generated `airlines.c` back (each name line carries its code in a comment) and writes `{"licence": ..., "airlines":
{"DLH": "LUFTHANSA", ...}}`, 966 names, 23 KB. Made from the C table, not from airlines.dat again, so the board and the
page always name the same airline. The page asks for it once, when the first card needs a name, and applies the same
callsign rule (three letters, then a digit). The page's credits name OpenFlights (ODbL 1.0), as the README does.
