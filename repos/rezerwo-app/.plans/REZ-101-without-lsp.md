# REZ-101: Tygodniowa liczba rezerwacji sal — plan zweryfikowany z kodem (bez LSP)

Status: szkic zweryfikowany z kodem 2026-12-15. Oryginał: `.plans/REZ-101.md` (bez zmian).
Metoda: lektura kodu (`grep`/`cat`) i uruchomienie `api/lib/Rezerwo.Finance.Weeks.dll` przez refleksję w skrypcie poza repo. Bez LSP.

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Źródło: OpenWiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week`.

- Tydzień biura: od poniedziałku 06:00 czasu lokalnego (włącznie) do następnego poniedziałku 06:00 czasu lokalnego (wyłącznie).
- Każde biuro we własnej strefie (`offices.time_zone`).
- Liczymy potwierdzone rezerwacje po `starts_at_utc`.
- Poniedziałek 00:00–05:59 czasu lokalnego należy do poprzedniego tygodnia.

Decyzje (z `.plans/REZ-101.md`): początek 06:00 wg OpenWiki; nazwa pola `weekly_booking_count`. Rozbieżność z `../rezerwo-reports/definicje.md` i `OccupancyWindow.cs` (00:00) — poza zakresem.

## Weryfikacja kroków oryginalnego planu

| # | Krok w oryginale | Werdykt | Dowód w kodzie |
|---|---|---|---|
| 1 | `TimeProvider` | OK | Zarejestrowany jako singleton: `api/src/Rezerwo.Api/Program.cs:10`. `RoomsController` go dziś nie wstrzykuje (`RoomsController.cs:11`) — trzeba dodać do primary constructora. |
| 2 | `FinanceWeek.LocalDay(now, zone)` zwraca UTC `DateTime` | **Błąd** | Refleksja: `LocalDay(DateTimeOffset, TimeZoneInfo) -> DateOnly`. Bez godziny nie rozstrzyga poniedziałku przed 06:00 (dla `2026-11-30T04:30Z` w Warszawie zwraca `30.11.2026`, a to jeszcze poprzedni tydzień). |
| 3 | „Użyj granic bez dodatkowego przeliczania strefy” | **Błąd** | `FinanceWeek.Bounds(DateOnly, TimeZoneInfo) -> (DateTime, DateTime)` zwraca **lokalne** pon. 06:00 → pon. 06:00 z `DateTimeKind.Unspecified` (np. `Bounds(2026-12-02, WAW)` = `2026-11-30T06:00` .. `2026-12-07T06:00`, identycznie dla Lizbony). Bez konwersji na UTC granica Warszawy byłaby przesunięta o 1 h (zimą), a w lecie o 2 h. |
| 4 | Liczenie po `starts_at_utc` | OK, z uwagą | `starts_at_utc` to `TEXT` (`api/db/migrations/001_init.up.sql`). Porównanie jest leksykalne — parametry muszą mieć ten sam format co zapis: przekazuj `DateTime` z `Kind=Utc` albo `DateTimeOffset` (handler zamienia na `UtcDateTime`, `Infrastructure/Db.cs:125-128`), tak jak `Availability` (`RoomsController.cs:70`) i `BookingService.cs:52-53`. Nie formatuj ręcznie stringów (`"O"`, `T`, `Z`). |
| 5 | Sale bez rezerwacji = 0 | OK | Zapytanie sal (`RoomsController.cs:22`) jest osobne — liczniki dociągnąć słownikiem z domyślną wartością 0, nie przez `INNER JOIN`. |
| 6 | Mapowanie na `Room` w `List` | OK | `Room` jest używany tylko w `RoomsController.List` (`RoomsController.cs:14,35`); admin i availability go nie używają → „tylko `GET /rooms` zwraca nowe pole” spełnione. Pozycyjny rekord — nowy parametr na końcu, jedyne `new Room(` do aktualizacji. Serializacja zostawia nazwy snake_case (`office_id` itd.), więc pole wyjdzie jako `weekly_booking_count`. |
| — | „Strefa przez projekcję `RoomRow`” (changes.md) | OK, brak w kodzie | `RoomRow` (`RoomsController.cs:78`) nie ma `time_zone`; zapytanie nie łączy `offices`. Trzeba dodać `JOIN offices` i parametr `time_zone`. Kolumny w `SELECT` trzymaj w kolejności parametrów rekordu (Dapper mapuje przez konstruktor). |

Wniosek: `FinanceWeek.Bounds` implementuje regułę z OpenWiki (06:00), więc warto go użyć zamiast liczyć ręcznie — ale z przesunięciem daty i konwersją na UTC (poniżej).

## Kroki implementacji (poprawione)

1. Wstrzyknij `TimeProvider` do `RoomsController` (`RoomsController(Db db, TimeProvider time)`). Pobierz `now = time.GetUtcNow()`.
2. Rozszerz zapytanie sal o `JOIN offices o ON o.id = rooms.office_id` i `o.time_zone`; dodaj `time_zone` do `RoomRow`. Filtr `officeId` i `is_active=1` bez zmian.
3. Dla każdej strefy/biura z wyników:
   - `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`,
   - `local = TimeZoneInfo.ConvertTime(now, zone).DateTime`,
   - `day = DateOnly.FromDateTime(local.AddHours(-6))` — przesunięcie sprawia, że pon. 00:00–05:59 trafia do poprzedniego tygodnia,
   - `(startLocal, endLocal) = FinanceWeek.Bounds(day, zone)`,
   - `startUtc = TimeZoneInfo.ConvertTimeToUtc(startLocal, zone)`, `endUtc = TimeZoneInfo.ConvertTimeToUtc(endLocal, zone)` — każda granica osobno (zmiana czasu w trakcie tygodnia; koniec ≠ początek + 168 h).
4. Dla każdego biura jedno zapytanie:
   `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN @ids GROUP BY room_id`,
   z `@start/@end` jako `DateTime` UTC (format zgodny z zapisem).
5. Filtr `equipment` zostaje w pamięci (`OrdinalIgnoreCase`, `RoomsController.cs:33`); licznik z punktu 4 (domyślnie 0).
6. Dodaj `int weekly_booking_count` na końcu rekordu `Room` (`Rooms/RoomModels.cs`) i uzupełnij `new Room(...)` w `List`.

Nie zmieniaj `OccupancyWindow` (liczy od 00:00, ma własny test `OccupancyWindowTests`).

## Testy — co wynika z kodu

- Framework: **NUnit** (`GlobalUsings.cs`), wzorzec HTTP + `JsonElement` jak w `HttpSmokeTests.cs`, nagłówek `X-User-Id: 1`.
- `ApiFactory` tworzy osobny plik SQLite w katalogu tymczasowym (`ApiFactory.cs:23`) — izolacja OK. Domyślny zegar: `2026-12-01T09:00:00Z` (`ApiFactory.cs:16`).
- **Seed zależy od zegara.** `SeedAsync` uruchamia się przy starcie hosta (`Program.cs:34`) i tworzy 20 „nadchodzących” rezerwacji: dni `now.Date+1..+5`, 09/11/13/15 UTC, sale `i % 5 + 1`, czyli po 4 na sale 1–5 (Warszawa) (`SqliteExtensions.cs:122-135`). Dlatego:
  - `Clock.AdjustTime(...)` wywołaj **przed** `CreateClient()`, inaczej seed użyje daty domyślnej;
  - oczekiwane liczniki muszą uwzględnić seed.
- Rezerwacje testowe wstaw **bezpośrednio SQL-em** (przez `app.Services.GetRequiredService<Db>()` po `CreateClient()`), nie przez API: granice o 06:00 łamią godziny pracy 08:00–20:00 (`BookingService.cs:40-44`, złota reguła 3), a rezerwacje w przeszłości łamią regułę 30 minut. To dane syntetyczne — tylko do testu granic.

### Proponowany zegar i oczekiwane wartości

Zegar: `2026-11-30T05:30:00Z` (poniedziałek, wcześniej niż domyślny).
- Warszawa: 06:30 lokalnie → nowy tydzień `2026-11-30T05:00Z` .. `2026-12-07T05:00Z`.
- Lizbona: 05:30 lokalnie → jeszcze poprzedni tydzień `2026-11-23T06:00Z` .. `2026-11-30T06:00Z`.
- Seed: po 4 rezerwacje dla sal 1–5 w dniach 1–5.12 → wszystkie w tygodniu Warszawy. Historyczne (październik) i Bzura (sala 6, nieaktywna) poza zakresem.

Dane testowe (wszystkie z `organizer_id=1`, `cost_center_id=1`, 30 min, chyba że podano koniec; w jednej sali bez nakładania — złota reguła 1):

| Sala | `starts_at_utc` | status | Liczy się? | Dlaczego |
|---|---|---|---|---|
| 2 Odra (WAW) | 2026-11-30T05:00Z | confirmed | tak | początek tygodnia (pon. 06:00 lokalnie) |
| 2 Odra | 2026-12-07T05:00Z | confirmed | nie | koniec tygodnia (wyłącznie) |
| 3 Warta (WAW) | 2026-11-30T04:59Z | confirmed | nie | pon. 05:59 lokalnie = poprzedni tydzień |
| 4 Narew (WAW) | 2026-11-30T04:00Z – 06:00Z | confirmed | nie | zaczęła się przed tygodniem, tylko nachodzi (inna sala, żeby nie łamać reguły braku nakładania) |
| 2 Odra | 2026-12-02T10:00Z | cancelled | nie | anulowana |
| 7 Tejo (LIS) | 2026-11-23T06:00Z | confirmed | tak | początek tygodnia Lizbony |
| 7 Tejo | 2026-11-30T06:00Z | confirmed | nie | koniec tygodnia Lizbony |
| 8 Douro (LIS) | 2026-11-23T05:59Z | confirmed | nie | przed początkiem tygodnia Lizbony |
| 9 Sado (LIS) | 2026-11-30T05:15Z | confirmed | tak | w Lizbonie to jeszcze stary tydzień, choć w Warszawie już nowy |

Oczekiwane (dokładne id i liczniki):
- `GET /rooms`: 1→4, 2→5, 3→4, 4→4, 5→4, 7→1, 8→0, 9→1; sala 6 nieobecna.
- `GET /rooms?officeId=2`: 7→1, 8→0, 9→1.
- `GET /rooms?equipment=TABLICA`: 1→4, 2→5, 3→4, 8→0.
- `GET /rooms/{id}/availability` i trasy admin nie zawierają `weekly_booking_count`.

## Kryteria akceptacji

- Użyj `ApiFactory.Clock` i odizolowanych danych w SQLite; zegar ustaw przez `Clock.AdjustTime` przed `CreateClient()`.
- Sprawdź odpowiedź HTTP jako `JsonElement`, bez nowego typu odpowiedzi C#.
- Warszawa i Lizbona w chwili między granicami ich tygodni (`2026-11-30T05:30Z`) mają różne granice.
- Rezerwacja na początku tygodnia jest liczona, na końcu nie; pon. 05:59 lokalnie nie.
- Rezerwacja zaczęta przed tygodniem i nachodząca na niego nie jest liczona.
- Anulowana nie jest liczona; sala bez pasujących rezerwacji ma 0.
- Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają.
- Tylko `GET /rooms` zwraca nowe pole.
- Sprawdź dokładne id sal i liczniki (tabela wyżej, łącznie z seedem).

## Niepewności

- `FakeTimeProvider.AdjustTime` — według mojej wiedzy pozwala cofnąć czas (w przeciwieństwie do `SetUtcNow`); nie sprawdzałem w tym repo. Pierwszy test potwierdzi.
- Zachowanie `Bounds` zbadane tylko dla kilku dat (listopad/grudzień 2026, 30.03.2025). Warto dodać test jednostkowy na tydzień ze zmianą czasu (24–31.03.2025).
- Dapper: mapowanie rekordu `RoomRow` przez konstruktor — trzymaj kolejność kolumn zgodną z parametrami; zweryfikuje `./check.sh api`.
