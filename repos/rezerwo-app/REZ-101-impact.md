# REZ-101: mapa wpływu zmiany początku tygodnia (pon. 00:00 → pon. 06:00)

Zakres: `GET /rooms` liczy `weekly_booking_count` w tygodniu od pon. 06:00 do pon. 06:00 czasu lokalnego biura (`.plans/REZ-101.md`, decyzja uczestnika z 2026-12-15).
Metoda: czytanie kodu i `grep` w `rezerwo-app`, `rezerwo-e2e`, `rezerwo-reports` oraz `.github/workflows/rooms-ci.yml`. Testów nie uruchamiałem. Kodu nie zmieniałem.

Legenda: **U** = ustalenie (potwierdzone w kodzie), **P** = przypuszczenie (wymaga decyzji albo kodu, którego jeszcze nie ma).

## Skutek ogólny

- **U** Dziś w kodzie nie ma żadnego miejsca, które liczy tydzień od 06:00. Reguła 06:00 pojawi się tylko w `RoomsController.List`. Wszystkie inne miejsca liczą tydzień od pon. 00:00 albo tylko po dacie.
- **U** Rozjazd z raportem to nie tylko rezerwacje z pon. 00:00–05:59. W pon. 00:00–05:59 czasu biura API pokaże **cały poprzedni tydzień**, a raport bez `--tydzien` już **nowy tydzień** (`raport_tygodniowy.py:63-64`). Przez 6 h każdego tygodnia liczby mogą się różnić całkowicie. Plan opisuje tylko węższy przypadek.
- **U** Seed (`SqliteExtensions.cs:79-145`) tworzy rezerwacje o 09, 11, 13 i 15 UTC. Nigdy nie wypadają w pon. 00:00–05:59 lokalnie (WAW, LIS). Na danych z seeda obie reguły dają te same liczniki rezerwacji.
- **U** Rooms CI uruchamia tylko vitest (`web`) i Playwright bez `REZERWO_API_URL` (`rooms-ci.yml:26,48`). Nie uruchamia `dotnet test`, `pytest` ani projektu `api` z e2e. Testy, które pękną, nie będą widoczne w CI. Złapie je dopiero `./check.sh api`, `pytest` albo ręczne uruchomienie e2e z API.

## rezerwo-app

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:14` | `RoomsController.List` | Jedyne miejsce zmiany. Nowy licznik liczy od pon. 06:00. Zegar ustawiony na pon. 00:00–05:59 lokalnie wybiera poprzedni tydzień. | U (z planu) |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:47-62` | `RoomsController.Availability` (`FinanceWeek.LocalDay`, `FollowingMidnightUtc`) | Liczy dobę lokalną, nie tydzień. Bez wpływu. Uwaga: korzysta z tej samej DLL `FinanceWeek`, ale z innych metod. | U |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-11` | `OccupancyWindow.ForOffice` | Liczy tydzień od pon. 00:00. W `api/src` nie ma wywołań (jest tylko test). Dziś bez wpływu na działanie. Rozbieżna z nową regułą. | U |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:10-17` | `Office_local_midnight_rotates_the_bucket` | Sprawdza początek tygodnia `2026-12-13T23:00Z` (pon. 00:00 WAW). Przy REZ-101 dalej przechodzi. Pęknie, jeśli ktoś ujednolici `OccupancyWindow` do 06:00 (plan: poza zakresem). | U |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-11` | `OccupancyCacheKey.ForOffice` | Kubełek tygodnia według daty od poniedziałku (epoka `2025-01-06`). Nie ma wywołań. Działa tylko na dacie, więc nie da się w nim wyrazić 06:00. Dziś bez wpływu. | U |
| — | j.w., gdyby klucz cache objął licznik `GET /rooms` | Klucz zmienia się o pon. 00:00, a licznik o 06:00. Przez 6 h cache trzymałby pod kluczem nowego tygodnia dane poprzedniego tygodnia. | P |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | `BookingExportKey.Build` | Tydzień ISO według lokalnej daty (pon. 00:00). Nie ma wywołań. Bez wpływu. Gdyby eksport miał zgadzać się z licznikiem, rezerwacje z pon. 00:00–05:59 trafią do innego tygodnia. | U / P |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `NextWeeklyOccurrence` | Dodaje 7 dni do daty. Nie zależy od początku tygodnia. | U |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:122-145` | seed `upcomingBookings` | Rezerwacje od `now.Date+1` względem zegara z chwili seeda (`ApiFactory.Clock` = `2026-12-01T09:00Z`, wtorek). Gdy test cofnie zegar przez `AdjustTime`, np. na `2026-11-30T05:30Z`, rezerwacje z seeda na 2–6.12 trafią do tygodnia WAW (30.11–7.12). Trzeba je doliczyć do oczekiwanych wartości albo wybrać zegar, przy którym są poza tygodniem. | U |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `ApiFactory.Clock` | Domyślnie wtorek, daleko od granicy. Istniejące testy HTTP (`HttpSmokeTests`) nie sprawdzają liczników. Zmiana ich nie dotyczy. | U |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs` (godziny 08:00–20:00, start ≥ now+30 min) | walidacja `POST /bookings` | Przez API nie da się utworzyć rezerwacji na granicy 06:00 ani 05:59. Testy granic muszą wstawiać dane bezpośrednio do SQLite. Granica 06:00 dotyczy więc w praktyce tylko danych spoza API (seed, import). | U (z `REZ-101-without-lsp.md`) |
| `web/apps/admin/components/occupancy-caption.ts:7-13` | `occupancyCaption` | Podpis zakresu „pon.–niedz.” według daty biura. Nie ma importów. Dziś bez wpływu. | U |
| — | j.w. w przyszłym panelu (REZ-100, poza zakresem) | W pon. 00:00–05:59 podpis pokaże nowy tydzień (np. „14–20 gru”), a liczba z API będzie dotyczyć poprzedniego tygodnia. | P |
| `web/packages/api-client/src/index.ts:48-51` | `ApiRoom`, `mapRoom` | Mapowanie pomija nieznane pola. Nowe pole nie psuje frontendu. Nie dotyczy początku tygodnia. | U |

## rezerwo-e2e

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Pęknie przez **nowe pole**, nie przez początek tygodnia: test sprawdza dokładny zestaw 7 kluczy. Uruchamia się tylko z `REZERWO_API_URL`, więc CI go pomija. | U |
| `tests/fixtures/occupancy-response.ts:1-10` | `occupancyAt`, `occupancyResponse` | Oczekuje `bookings_in_week: 1` przy zegarze `2026-12-13T23:00Z` (pon. 00:00 WAW). Według reguły 06:00 to jeszcze tydzień 7.12 06:00 – 14.12 06:00. Obie rezerwacje (`22:59:59Z`, `23:00:00Z`) wpadają do niego, więc wynik to **2**, nie 1. Używa też nazwy `bookings_in_week`, a nie `weekly_booking_count`. Fixture nie jest nigdzie importowany, więc dziś żaden test nie pęknie. | U |
| — | j.w., jeśli ktoś podepnie fixture do testu `GET /rooms` | Test pęknie przez wynik (2 ≠ 1) i nazwę pola. | P |
| `tests/fixtures/admin-kpi.json:7` | `nextGroupAt` = `2027-01-04T00:00:00+01:00` | Następny tydzień od pon. 00:00. Według reguły 06:00 byłoby `06:00`. Nie jest importowany. Dziś bez wpływu. | U |
| `tests/support/booking-summary.ts:1-6` | `ledgerBucket` | Poniedziałek według daty (bez godziny). Nie ma importów. Według daty nie da się wyrazić 06:00. | U |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | Wiersze tygodniowe według daty poniedziałku. Nie jest importowany. Gdyby CSV miał się zgadzać z API, wiersz dzienny nie rozdzieli pon. 00:00–05:59. | U / P |
| `tests/fixtures/dashboard-calendar.ts` | `firstDayOfWeek: 1` | Pierwszy dzień tygodnia w kalendarzu UI. Godzina nie ma znaczenia. Bez wpływu. | U |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | +7 dni. Bez wpływu. | U |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | — | Nie dotyczą tygodnia ani liczników (dane przykładowe, bez API). Bez wpływu. | U |

## rezerwo-reports

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `definicje.md` sekcje „Week”, „Bookings in a week”, „Field name in other systems” | — | Definicja mówi: pon. 00:00 – koniec niedzieli, pole `bookings_in_week`. Wymaga też, by inne systemy dawały te same wyniki. Po REZ-101 API świadomie łamie tę definicję (początek tygodnia i nazwa pola). | U |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Liczy od pon. 00:00 (`time.min`). Po REZ-101 raport i API dadzą różne liczby: (a) dla rezerwacji z pon. 00:00–05:59, (b) przez cały poniedziałek do 06:00, gdy raport działa bez `--tydzien` (patrz „Skutek ogólny”). | U |
| `raport_tygodniowy.py:63` | `rows_for_report` (`local_day = now.astimezone(zone).date()`) | Wybiera tydzień według daty. Przy przejściu na 06:00 trzeba przesunąć chwilę o −6 h przed `.date()`, tak jak w kroku 2 planu. | U |
| `tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Dziś przechodzi. Po przejściu raportu na 06:00 **pęknie**: o pon. 00:30 WAW to wciąż poprzedni tydzień. Rezerwacja `2026-12-14T09:00Z` wypada poza nim, więc licznik = 1, a test oczekuje 2. | U (logika testu) / P (czy raport zmienimy) |
| `tests/test_raport.py:65-75` | `test_boundary_and_dst_week_end_are_local_boundaries` | Po przejściu raportu na 06:00 **pęknie**. `2026-12-13T23:00Z` (pon. 00:00) wpada do tygodnia 7.12, więc 2 ≠ 1. To samo w części DST: `2026-03-29T22:00Z` daje 2 ≠ 1. | U (logika testu) / P |
| `tests/test_raport.py:57-62` | `test_report_uses_starts_not_created_at` | Rezerwacja w pon. 10:00 lokalnie. Wynik ten sam przy obu regułach. | U |
| `tests/test_raport.py` (pozostałe) | anulowane, puste sale, JSON | Bez wpływu. | U |
| `sql/manager_digest.sql` | `cutoff.date_from` | Poniedziałek według daty (`booking_day_local`). Agregat dzienny nie rozdzieli pon. 00:00–05:59, więc nie da się w nim odwzorować 06:00. Tabela `room_occupancy_day` nie istnieje w schemacie aplikacji ani nie jest nigdzie używana. | U |
| `sql/office_utilization.sql` | `date_trunc('week', …)` | Składnia PostgreSQL, tydzień od pon. 00:00. Źródło `booking_fact` nie istnieje w schemacie. Po zmianie dałoby inny podział niż API. | U / P |
| `sql/room_history.sql` | `strftime('%Y-P%W', …)` | Numer tygodnia od poniedziałku według daty. To samo ograniczenie dzienne. Nieużywany. | U |
| `exports/finance_partition.py:4-9` | `partition_key` (epoka `2025-01-06`) | Partycja tygodniowa według daty. Test `tests/test_export_contract.py:6-8` sprawdza zmianę partycji w poniedziałek. Według daty nie da się wyrazić 06:00. Gdyby partycje miały zgadzać się z API, test i funkcja wymagałyby `datetime`. | U / P |
| `sql/data_freshness.sql`, `exports/rolling_activity.py` | okna kroczące 7 dni | Nie zależą od początku tygodnia. | U |

## Przypuszczenia i otwarte pytania

1. **P** Office manager porówna liczby z API (REZ-101) z raportem tygodniowym. W poniedziałek rano (do 06:00) zobaczy inne tygodnie. Potrzebne osobne zgłoszenie na ujednolicenie raportu i `definicje.md` (plan już to przewiduje). Proponuję rozszerzyć opis zgłoszenia o przypadek „zegar w pon. przed 06:00”.
2. **P** Jeśli raport przejdzie na 06:00, `--tydzien RRRR-MM-DD` zostaje sensowny (data → `Bounds` tygodnia). Tryb domyślny wymaga przesunięcia −6 h. Dwa testy raportu wymagają wtedy świadomej zmiany oczekiwań. To nie jest ukrywanie regresji, tylko zmiana reguły.
3. **P** Nieużywane helpery tygodniowe (`OccupancyWindow`, `OccupancyCacheKey`, `BookingExportKey`, `occupancyCaption`, fixtures e2e) wyglądają na przygotowane pod REZ-100. Każdy z nich zakłada pon. 00:00 albo samą datę. Podpięcie któregokolwiek do licznika z REZ-101 bez zmiany da błąd na granicy 00:00–06:00.
4. **P** Nie sprawdzałem treści strony OpenWiki. Regułę 06:00 przyjmuję za planem (`.plans/REZ-101.md`, sekcja „Reguła tygodnia”).
