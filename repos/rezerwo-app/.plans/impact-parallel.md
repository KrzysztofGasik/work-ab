# REZ-101: wspólna mapa wpływu (analiza równoległa)

Źródło zmiany: `.plans/REZ-101-with-lsp.md`. `GET /rooms` zwraca `weekly_booking_count`. Tydzień trwa od pon. 06:00 do pon. 06:00 czasu lokalnego biura.
Metoda: trzech podagentów równolegle, po jednym na projekt. Wszystko tylko do odczytu. Podagent reports uruchomił testy raportu w pamięci (z obejściem dla Pythona 3.9) w trzech wariantach reguły. `git status` po nim był czysty. Pozostali niczego nie uruchamiali.
Trzy nowe twierdzenia podagenta app (brak `[Authorize]`, reguła 9 w REZ-100, strefa w `minimum_notice`) sprawdziłem sam w kodzie.

Legenda: **U** = ustalenie potwierdzone w kodzie albo symulacją, **P** = przypuszczenie.

## Najważniejsze wnioski (przekrój projektów)

1. **U: CI nie sprawdza niczego, co zmienia REZ-101.** `rooms-ci.yml` uruchamia tylko vitest (`web`) i Playwright z projektami `booking` i `admin` na danych mock. Nie ma tam `dotnet test` (`./check.sh api`), `pytest` ani projektu `api` w e2e, który powstaje tylko przy ustawionym `REZERWO_API_URL`. Zielone CI nie potwierdza REZ-101.
2. **U: w poniedziałek 00:00–05:59 czasu biura API i raport pokazują różne tygodnie.** API pokaże poprzedni tydzień, raport bez `--tydzien` już nowy (`raport_tygodniowy.py:63`). Przy poprawnych danych (rezerwacje 08:00–20:00) liczby dla tego samego tygodnia są identyczne. Rozjazd wynika z wyboru tygodnia według „teraz” i z nazwy pola, a nie z samych granic.
3. **U: REZ-101 łamie spisaną definicję.** `definicje.md:3` wymaga takich samych wyników w innych systemach, a `definicje.md:23` nazwy pola `bookings_in_week`. Plan mówi tylko o „rozjeździe z raportem”.
4. **U: luka w dostępie spoza planu.** REZ-100, reguła 9: liczniki widzi tylko office manager biura i admin, „także przez API”. `RoomsController` nie ma `[Authorize]` (inne kontrolery mają), więc licznik dostanie każdy, także anonim. Potrzebna decyzja: zrobić w REZ-101 albo jawnie odłożyć.
5. **U: wszystkie istniejące helpery tygodniowe zakładają pon. 00:00 albo samą datę i nikt ich nie wywołuje.** Chodzi o `OccupancyWindow`, `OccupancyCacheKey`, `BookingExportKey`, `occupancyCaption`, fixtures w e2e i `sql/*` w reports. Dziś nic nie psują. **P:** podpięcie któregoś pod licznik (np. w REZ-100) da błąd na granicy 00:00–06:00.

## rezerwo-app

### Zależności

| Plik:linia | Symbol | Skutek | U/P |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:10-11` | `RoomsController(Db db)`, brak `[Authorize]` | Trzeba dodać `TimeProvider` (`Program.cs:10`, w testach `ApiFactory.cs:26-27`). Trasa anonimowa, a REZ-100 r. 9 wymaga ograniczenia dostępu. | U |
| `Rooms/RoomsController.cs:20-24, 78-86` | zapytanie `List`, `file record RoomRow` | Brak `JOIN offices` i pola `time_zone`. Trzeba je dodać. | U |
| `Rooms/RoomsController.cs:35-43` | `new Room(...)` | Jedyne miejsce tworzenia `Room`. Dochodzi jeden argument. | U |
| `Rooms/RoomModels.cs:3-11` | `record Room` | Nowy parametr `weekly_booking_count`. Pozostałe trasy go nie dotykają. | U |
| `Rooms/RoomsController.cs:46-75` | `Availability` (`FinanceWeek.LocalDay`, `FollowingMidnightUtc`) | Liczy dobę, nie tydzień. Bez wpływu. | U |
| `Rooms/OccupancyWindow.cs:5-12` + `OccupancyWindowTests` | tydzień od pon. 00:00 | Wywołuje go tylko test. Po REZ-101 w kodzie będą dwie definicje tygodnia, a test utrwala tę starą. | U |
| `Maintenance/OccupancyCacheKey.cs`, `Billing/BookingExportKey.cs`, `Bookings/RecurrenceSlot.cs`, `Maintenance/AuditRetention.cs` | helpery tygodniowe i 7-dniowe | Nieużywane. Działają tylko po dacie albo przez +7 dni. Bez wpływu. | U |
| `Infrastructure/SqliteExtensions.cs:122-148` | seed: 20 rezerwacji, `now+1..now+5`, 09–15 UTC, sale 1–5 (po 4 na salę) | Wpływa na dokładne liczniki w testach HTTP (patrz luki). Nigdy nie wypada w pon. 00–06 lokalnie. | U |
| `Infrastructure/SqliteExtensions.cs:11-12` | seed tylko przy pustej bazie | W `dev.db` rezerwacje „nadchodzące” z czasem przechodzą w przeszłość, więc ręczny test w dev zwykle pokaże 0. | U |
| `Program.cs:30-35` | migracja i seed przy starcie hosta | `AdjustTime` musi być przed `CreateClient()` **i** przed pierwszym odczytem `app.Services`. | U / P (leniwy start) |
| `Infrastructure/Db.cs:110-129` | `SqliteDateTimeOffsetHandler`, kolumny TEXT | Porównanie leksykalne. Granice trzeba przekazywać jako `DateTime` UTC. Tekst ISO wpisany ręcznie może dać fałszywe wyniki. | U / P (dokładny format) |
| `Bookings/BookingService.cs:40-44` | godziny 08:00–20:00 | `POST` odrzuci rezerwacje na pon. 06:00 i 05:59. Dane graniczne trzeba wstawiać SQL-em. | U |
| `Bookings/BookingService.cs:30-37` | `minimum_notice` | Błąd: `start` jest liczony w strefie Warszawy, `now` w strefie biura. Dla Lizbony przejdzie rezerwacja nawet do ok. 30 min przed `now`. Poza REZ-101, ale psuje dane wstawiane przez `POST`. | U |
| `web/packages/api-client/src/index.ts:48-53` | `mapRoom` | Pomija nadmiarowe pola. Bez zmian w `web`. | U |
| `web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Nieimportowany. Podpis tygodnia od poniedziałku po samej dacie. **P:** w przyszłym panelu nie zgodzi się z regułą 06:00. | U / P |

### Miejsca wymagające zmian

1. `Rooms/RoomModels.cs`: dodać `weekly_booking_count`. W planie.
2. Nowy `Rooms/FinanceWeekWindow.cs`: pon. 06:00, przed 06:00 poprzedni tydzień, każda granica osobno do UTC. W planie (jako rekomendacja).
3. `Rooms/RoomsController.cs`: `TimeProvider`, `JOIN offices`, `time_zone`, `COUNT ... GROUP BY room_id` dla każdej strefy, domyślne 0. W planie. **Poza planem:**
   - decyzja o dostępie (REZ-100 r. 9);
   - obsługa nieznanej `time_zone`: `FindSystemTimeZoneById` rzuci wyjątek i cała lista skończy się błędem 500 (nowe ryzyko, dziś `List` nie czyta strefy).
4. Nowe testy `FinanceWeekWindowTests.cs` i `WeeklyRoomCountTests.cs`. W planie.
5. Opcjonalnie osobne zgłoszenie: `BookingService` `minimum_notice`.

## rezerwo-e2e

### Zależności

| Plik:linia | Symbol | Skutek | U/P |
|---|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | dokładna lista 7 kluczy | **Pęknie** przez nowe pole. Uruchamia się tylko przy ustawionym `REZERWO_API_URL`, więc CI go pomija. Nie sprawdza typu ani wartości. | U |
| `playwright.config.ts:6,23-25,27-44` | projekt `api`, globalny `webServer` | Bez zmiennej projekt nie istnieje. Przy `--project api` i tak startują serwery `web` na portach 3000 i 3001, a API trzeba uruchomić osobno. | U |
| `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts` | UI na danych mock (`apiMode` = `mock`) | Bez wpływu. | U |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt = 2026-12-13T23:00Z`, `bookings_in_week: 1` | Nieimportowany. Według reguły 06:00 to jeszcze tydzień [7.12 05:00Z, 14.12 05:00Z), więc obie rezerwacje się liczą i wynik to **2**, nie 1. Stara nazwa pola. | U |
| `tests/fixtures/admin-kpi.json:7` | `nextGroupAt: 2027-01-04T00:00+01:00` | Nieimportowany. Granica pon. 00:00. **P:** czy grupy KPI to ten sam tydzień. | U / P |
| `tests/support/booking-summary.ts` | `ledgerBucket` | Nieimportowany. Cały poniedziałek przypisuje do nowego tygodnia (np. pon. 14.12 05:30 WAW → `2026-12-14`, a według REZ-101 to tydzień od 7.12). | U |
| `tests/fixtures/finance-csv.ts`, `dashboard-calendar.ts` | sama data, `endDateInclusive: true` | Nieimportowane. Nie wyrażą granicy 06:00. Przedział zamknięty jest sprzeczny z półotwartym. | U / P |
| `tests/fixtures/recurring-booking.ts` | +7 dni | Bez wpływu. | U |

### Miejsca wymagające zmian

1. `tests/api-rooms.spec.ts`: dopisać `"weekly_booking_count"` (ostatni na posortowanej liście). W planie.
2. Tamże: sprawdzić, że wartość jest nieujemną liczbą całkowitą. Poza planem.
3. Fixtures z regułą 00:00 albo `bookings_in_week`: usunąć albo oznaczyć jako regułę raportową. Poza planem, do decyzji zespołu.
4. `README.md` w sekcji „API contract”: dopisać, że CI tego testu nie uruchamia. Poza planem.

## rezerwo-reports

### Zależności

| Plik:linia | Symbol | Skutek | U/P |
|---|---|---|---|
| `definicje.md:3-23` | tydzień od pon. 00:00, wymóg zgodności, `bookings_in_week` | API po REZ-101 łamie oba wymagania. | U |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Pon. 00:00, zmiana czasu obsłużona poprawnie. Rozjazd z API tylko dla rezerwacji z pon. 00:00–05:59 (przy poprawnych danych takich nie ma). | U / P (dane produkcyjne) |
| `raport_tygodniowy.py:63` | `local_day = now.astimezone(zone).date()` | Wybór tygodnia po samej dacie. W pon. przed 06:00 raport pokazuje inny tydzień niż API. Symulacja dla pon. 00:30 WAW: raport daje 2, wariant zgodny z API daje 1. | U |
| `raport_tygodniowy.py:28-34, 88-93` | `--tydzien` | Przy regule 06:00 trzeba opisać, co oznacza data. | U |
| `raport_tygodniowy.py:72` | klucz JSON `bookings_in_week` | Inna nazwa niż w API. | U |
| `tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030...` | Dziś przechodzi. Po przejściu raportu na pełną regułę 06:00 **pęka** (1 zamiast 2). Sama zamiana `time.min` na `06:00` przechodzi, ale wtedy raport jest niezgodny z API. | U (symulacja) |
| `tests/test_raport.py:65-75` | `test_boundary_and_dst...` | Po przejściu na 06:00 **pęka** w obu wariantach (l.70: 2 zamiast 1). Asercja dla zmiany czasu (l.75) też dałaby 2 zamiast 1. | U (symulacja) |
| `tests/test_raport.py` (pozostałe 4) | rezerwacje o 09:00Z | Przechodzą w każdym wariancie. | U |
| `sql/manager_digest.sql`, `room_history.sql`, `office_utilization.sql`, `data_freshness.sql` | tydzień po dacie / `date_trunc` (PostgreSQL) / okno kroczące | Tabele źródłowe nie istnieją w migracjach aplikacji, pliki są nieużywane. Agregaty dzienne nie wyrażą 06:00. `%W` dzieli tydzień na przełomie roku, niezależnie od REZ-101. | U |
| `exports/finance_partition.py` + `tests/test_export_contract.py` | partycja tygodniowa po dacie (epoka 2025-01-06) | REZ-101 jej nie łamie. **P:** gdyby partycje miały odpowiadać tygodniowi z API, trzeba by przejść na datę z godziną. | U / P |
| `exports/rolling_activity.py` | okno 7 dni | Bez wpływu. Nazwa myli. | U |

### Miejsca wymagające zmian (gdyby ujednolicać raport, poza zakresem REZ-101)

`definicje.md` (reguła i nazwa pola, najpierw decyzja), `_week_bounds` (06:00), `raport_tygodniowy.py:63` (`now_lokalnie − 6h`), opis `--tydzien` w kodzie i README, klucz JSON (zmiana kontraktu), dwa testy z `test_raport.py`. `sql/*` zostawić albo usunąć osobno.

## Luki w testach (zbiorczo)

**CI i środowisko**
- **CI:** brak `dotnet test`, `pytest` i projektu `api` w e2e (U). Wszystko po stronie REZ-101 sprawdza się tylko lokalnie: `./check.sh api`, `pytest`, `REZERWO_API_URL=http://localhost:5078 npm test -- --project api` przy działającym API.
- **Python:** wymagany 3.10+ (`str | None`), a wersja nigdzie nie jest zapisana. Systemowy 3.9 nie zaimportuje raportu (U).

**Testy HTTP w API**
- **Seed:** zegar `2026-11-30T05:30Z` z „mocniejszego wariantu” planu otwiera dla WAW tydzień 30.11–7.12. Seed z 1–5.12 dokłada wtedy po +4 dla sal 1–5. Plan opisuje seed tylko dla `04:30Z` (U). Trzeba doliczyć seed do oczekiwań albo użyć sal Lizbony (7–9).
- **Kolejność:** odczyt `app.Services` przed `AdjustTime` uruchomi seed ze starym zegarem. `SetUtcNow` w tył rzuca wyjątek (U, XML pakietu 9.10.0).
- **Wstawianie przez Dapper:** `starts_at_utc` jako ręczny tekst ISO zamiast `DateTime` może dać fałszywe wyniki (P). Brak też testu, że rezerwacja utworzona przez `POST` jest liczona.

**Brakujące przypadki**
- Brak testów nieznanej `time_zone` (błąd 500), dostępu (REZ-100 r. 9), sali bez rezerwacji dodanej przez admina oraz `officeId` bez sal.
- Zmiana czasu: plan ma tylko tydzień 169 h dla Warszawy. Brak tygodnia 167 h (marzec) i Lizbony ze zmianą czasu. W raporcie brak jesiennej zmiany czasu i drugiej strefy.
- Brak testów kontraktu e2e na typ i wartość pola oraz na sale z `0`.

**Martwy kod i fałszywe sygnały**
- Martwe fixtures i helpery (e2e, `sql/*`, `occupancyCaption`, `OccupancyWindow`) zawierają starą regułę i nic ich nie sprawdza.
- `HttpSmokeTests` i `api-client/index.test.ts` przejdą, ale niczego nie mówią o nowym polu.

## Rozbieżności z `REZ-101-with-lsp.md`

1. Brak reguły dostępu z REZ-100 r. 9 (U).
2. Brak obsługi nieprawidłowej `time_zone` (U dla kodu, P dla realnego ryzyka).
3. „Mocniejszy wariant” `05:30Z` pomija wpływ seeda (U).
4. Wiersz #6: wyjątek `SetUtcNow` jest już potwierdzony w pakiecie, nie tylko w dokumentacji (U).
5. Wiersz #8 jest niepełny: zła strefa w `minimum_notice` dla Lizbony (U).
6. Krok 4 i ryzyka: „e2e złamie się” dzieje się tylko przy ręcznym uruchomieniu. Plan nie mówi, że CI nie obejmuje testów API, e2e API ani raportu (U).
7. Ryzyka: plan pomija, że w pon. 00:00–05:59 API i raport pokazują różne tygodnie, i że `definicje.md` wprost wymaga zgodności (U).
8. Pozostałe twierdzenia planu (#1–3, 7, 9, 10, 12, 13, wzory granic, 169 h, daty) są zgodne z kodem i kalendarzem (U). Typ zwracany `FinanceWeek.Bounds` nie był sprawdzany (P, nieużywany).
