# REZ-101 — analiza wpływu (solo, jeden wątek)

Podstawa: `.plans/REZ-101-with-lsp.md`. Weryfikacja przez odczyt plików w `rezerwo-app`, `../rezerwo-e2e`, `../rezerwo-reports` i `.github/workflows/rooms-ci.yml` (root warsztatu). Bez LSP, bez OpenWiki, bez podagentów. Nie czytano pozostałych analiz wpływu (`REZ-101-impact.md`, `impact-parallel.md`).

## TL;DR

- **Zmiana kodu tylko w `rezerwo-app/api`** (3 pliki + 2 testy) i **1 linia w `rezerwo-e2e`**. `web` i `rezerwo-reports` bez zmian w kodzie.
- **Największe ryzyko to nie kod, tylko CI:** Rooms CI **nie uruchamia testów .NET** ani **testu kontraktu `api-rooms.spec.ts`** (projekt `api` aktywny tylko z `REZERWO_API_URL`, którego CI nie ustawia). Zielone CI ≠ zweryfikowana zmiana.
- **Rozjazd semantyczny z `rezerwo-reports`** (pon. 00:00 vs 06:00, `bookings_in_week` vs `weekly_booking_count`) — `definicje.md` wprost wymaga tych samych wyników w innych systemach. Plan traktuje to jako świadomą decyzję; trzeba ją udokumentować i założyć zgłoszenie.
- **Pułapka w testach HTTP:** format tekstu `starts_at_utc` — wstawiaj granice jako `DateTime` przez Dapper, nie jako ISO-string z `T`/`Z` (porównanie leksykalne).

## Mapa zależności

```
GET /rooms (RoomsController.List)
 ├─ Room (RoomModels.cs)            ── jedyny producent: List  ── kontrakt JSON
 │    ├─ web/packages/api-client mapRoom()     → ignoruje nadmiarowe pola (OK)
 │    │    └─ BookingPage.tsx, AdminPage.tsx    → bez zmian
 │    ├─ rezerwo-e2e/tests/api-rooms.spec.ts   → DOKŁADNY zestaw kluczy (złamie się)
 │    └─ HttpSmokeTests (status 200, Tejo po nazwie) → OK
 ├─ RoomRow (file record)           ── + time_zone, JOIN offices
 ├─ TimeProvider (Program.cs:10)    ── nowa zależność konstruktora
 │    └─ ApiFactory.Clock (FakeTimeProvider, 2026-12-01T09:00Z) → seed + licznik
 ├─ FinanceWeekWindow (nowy)        ── wzorzec jak OccupancyWindow
 └─ bookings (status, starts_at_utc) ── indeks ix_bookings_room_time(room_id,starts_at_utc,…) pokrywa zapytanie

Równoległe definicje „tygodnia” (NIE wołane przez /rooms, ale semantycznie konkurujące):
 - api: OccupancyWindow (pon. 00:00), Rezerwo.Finance.Weeks.FinanceWeek (lib DLL)
 - reports: raport_tygodniowy._week_bounds (pon. 00:00), sql/manager_digest.sql, sql/room_history.sql (%W), exports/finance_partition.py
 - e2e fixtures: occupancy-response.ts (bookings_in_week, granica 00:00), admin-kpi.json, booking-summary.ts — nieużywane przez żaden spec
```

## rezerwo-app

### Miejsca wymagające zmian

| Plik | Zmiana | Potwierdzenie w kodzie |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | `Room` + `int weekly_booking_count` (na końcu) | `Room` pozycyjny rekord, `new Room(` tylko w `RoomsController.cs:35` |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | ctor `(Db db, TimeProvider time)`; `JOIN offices`, `o.time_zone` w `SELECT`; `RoomRow` + `string time_zone`; zapytanie `COUNT` per strefa; mapowanie `GetValueOrDefault(id, 0)` | dziś `RoomsController(Db db)` (`:11`), `SELECT` bez `JOIN` (`:21-22`), `RoomRow` bez strefy (`:78-86`) |
| `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` (nowy) | czysta funkcja granic tygodnia pon. 06:00 | analogia: `OccupancyWindow.cs` |
| `api/tests/Rezerwo.Api.Tests/FinanceWeekWindowTests.cs` (nowy) | unit: DST, pon. 05:59:59/06:00, WAW vs LIS | wzorzec: `OccupancyWindowTests.cs` |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy) | HTTP z `ApiFactory`, `Clock.AdjustTime` przed `CreateClient()` | `ApiFactory.cs:16-28`, seed w `Program.cs:30-35` |

Bez zmian (potwierdzone): `AdminRoomsController` (typy anonimowe), `Availability` (`object`), `OfficesController`, `tools/DbAdmin`, `web/*` (`mapRoom` w `web/packages/api-client/src/index.ts:48-51` mapuje jawnie znane pola), migracje (brak nowej kolumny — wartość liczona).

### Uwagi do planu (nowe względem `REZ-101-with-lsp.md`)

1. **Format `starts_at_utc` w danych testowych.** Kolumna `TEXT`; seed i `BookingService` zapisują przez parametr `DateTime` (Microsoft.Data.Sqlite formatuje go jako `yyyy-MM-dd HH:mm:ss…` — *do potwierdzenia jednym testem*). Jeśli test wstawi `"2026-11-30T05:00:00Z"` jako string, porównanie leksykalne z parametrem `DateTime` pomyli się w obrębie tego samego dnia (`'T'` > `' '`). To dokładnie przypadek graniczny, który test ma sprawdzać → **fałszywie zielony/czerwony test**. Że mieszane formaty to realny problem, potwierdza `rezerwo-reports/raport_tygodniowy.py::_utc` (akceptuje oba). Zalecenie: w `WeeklyRoomCountTests` wstawiać `DateTime` z `DateTimeKind.Utc` przez Dapper.
2. **Seed przy zegarze `2026-11-30T04:30Z` — zweryfikowane:** historyczne 56 rezerwacji = 1–14.10, Bzura = 17–20.10, nadchodzące 20 = 1–5.12. Żadna nie wpada w tydzień 23.11 06:00 → 30.11 06:00. Wybór z planu jest poprawny; oczekiwane liczniki = tylko dane wstawione w teście.
3. **`COUNT(*)` zwraca `long`.** Mapowanie na `int` przechodzi przez zarejestrowany `SqliteInt32Handler` (`Db.cs`), ale przy materializacji do value tuple `(int, int)` warto mieć test, który to rzeczywiście ćwiczy (każdy test HTTP z licznikiem > 0 to robi).
4. **`HttpSmokeTests` przy domyślnym zegarze (wt. 2026-12-01 09:00Z)** — po zmianie `/rooms` wykona 2 dodatkowe zapytania; nadal tylko status 200. Nie sprawdza wartości → nie wykryje błędu licznika.
5. **Zapytanie per strefa:** `IN @ids` po filtrze `officeId`, ale *przed* filtrem `equipment` (filtr jest w pamięci). Można liczyć dla sal już przefiltrowanych — drobna optymalizacja, nie wymóg.

## rezerwo-e2e

### Miejsca wymagające zmian

| Plik | Zmiana |
|---|---|
| `tests/api-rooms.spec.ts` | dopisać `"weekly_booking_count"` do posortowanej listy kluczy (po `.sort()` trafia na koniec, po `"office_id"`) |

Bez zmian: `booking.spec.ts`, `admin-rooms.spec.ts` (UI nie zmienia się — `admin-rooms` liczy kolumny/wiersze tabeli, które pochodzą z `mapRoom`).

### Luki

- **`api-rooms.spec.ts` nie działa w CI.** `playwright.config.ts` dodaje projekt `api` tylko gdy ustawione `REZERWO_API_URL`; `rooms-ci.yml` go nie ustawia ani nie uruchamia API. Zarówno złamanie, jak i naprawa kontraktu przejdą w CI niezauważone. Uruchomić lokalnie: `REZERWO_API_URL=http://localhost:5078 npx playwright test --project=api` (port z `web/packages/api-client`; *zweryfikować* z `launchSettings`).
- Test kontraktu sprawdza tylko **klucze**, nie typ ani wartość `weekly_booking_count`. Wobec realnego zegara wartość jest niedeterministyczna, więc sensowna asercja e2e to co najwyżej `Number.isInteger(x) && x >= 0`.
- Fixture `tests/fixtures/occupancy-response.ts` koduje **inną semantykę** (`bookings_in_week`, granica 00:00) i nie jest importowany przez żaden spec. Nie używać go jako wzorca dla REZ-101; nie modyfikować (repo zakazuje zmian domenowych).

## rezerwo-reports

### Miejsca wymagające zmian

Brak zmian w kodzie (repo czyta tylko schemat SQLite; REZ-101 nie zmienia schematu). `raport_tygodniowy.py`, `sql/*`, `exports/*`, `tests/*` — nienaruszone; `pytest` powinien przejść bez zmian.

### Wpływ semantyczny (wymaga decyzji, nie kodu)

| Aspekt | `definicje.md` / raport | Plan REZ-101 | Skutek |
|---|---|---|---|
| Początek tygodnia | pon. 00:00 lokalnie | pon. 06:00 lokalnie (OpenWiki `finance-week`) | rozjazd tylko dla rezerwacji pon. 00:00–05:59 i nd./pon. na granicy; przy regule 08:00–20:00 w praktyce zero, ale nie dla danych spoza reguł (import, seed, DbAdmin) |
| Nazwa pola | `bookings_in_week` („Systems that expose this metric as a field, such as APIs… name it `bookings_in_week`”) | `weekly_booking_count` | odbiorca porównujący API z eksportem JSON raportu dostanie dwie nazwy na „tę samą” metrykę |
| Statusy | tylko `confirmed` | tylko `confirmed` | zgodne |
| Pole czasu | `starts_at_utc` | `starts_at_utc` | zgodne |
| Aktywne sale, 0 dla pustych | tak | tak | zgodne |

Rekomendacja: odnotować decyzję w `.plans/REZ-101-clarifications.md` (`## Decisions`) z odnośnikiem do OpenWiki, a w `rezerwo-reports` założyć osobne zgłoszenie na ujednolicenie definicji (albo `definicje.md`, albo API) — zgodnie z sekcją „Ryzyka” planu. Brakuje testu, który pilnowałby zgodności API z raportem — to luka z wyboru, nie przeoczenie.

## Luki w testach — zestawienie

| # | Luka | Gdzie | Waga | Propozycja |
|---|---|---|---|---|
| 1 | CI nie uruchamia `dotnet test` | `.github/workflows/rooms-ci.yml` | **wysoka** | uruchomić `./check.sh api` lokalnie przed PR; zgłosić brak joba (zmiana CI poza zakresem REZ-101) |
| 2 | CI nie uruchamia `api-rooms.spec.ts` | `rooms-ci.yml` + `playwright.config.ts` | **wysoka** | uruchomić lokalnie z `REZERWO_API_URL`; wspomnieć w PR |
| 3 | Dane graniczne jako ISO-string vs `DateTime` | `WeeklyRoomCountTests` | **wysoka** (fałszywe wyniki) | wstawiać `DateTime` UTC przez Dapper |
| 4 | Brak testu, że `weekly_booking_count` jest liczbą całkowitą w JSON | e2e / HTTP | średnia | w teście HTTP `GetProperty("weekly_booking_count").ValueKind == Number` |
| 5 | Brak testu filtru `equipment` + licznik dla sali odfiltrowanej przez `officeId` z innej strefy | HTTP | średnia | jest w planie (`?officeId=2`, `?equipment=TABLICA`) — dopilnować dokładnych `id → count` |
| 6 | Rezerwacja sali nieaktywnej (Bzura, id 6) nie może „przeciec” | HTTP | niska | sala 6 nieobecna na liście — jest w planie |
| 7 | Brak testu wydajności / N+1 | — | niska | 1 zapytanie na strefę; przy 2 biurach pomijalne — świadomie bez testu |
| 8 | Rozjazd API ↔ raport niepilnowany | cross-repo | niska (świadoma decyzja) | osobne zgłoszenie |
| 9 | Kolejność `AdjustTime` → `CreateClient()` | HTTP | średnia | seed jest idempotentny (`COUNT(*) FROM offices > 0` → return) — zegar ustawiony po starcie hosta nie przesunie seeda; ustawiać przed `CreateClient()` |

## Kolejność weryfikacji po implementacji

1. `./check.sh api` (unit + HTTP; lokalnie — CI tego nie zrobi).
2. API lokalnie + `REZERWO_API_URL=… npm test -- --project=api` w `../rezerwo-e2e`.
3. `pytest` w `../rezerwo-reports` — kontrolnie, oczekiwane bez zmian.
4. Rooms CI na PR (web unit + e2e booking/admin) — oczekiwane zielone, ale **nie** potwierdza REZ-101.

## Niepewności

- Format tekstu `DateTime` w Microsoft.Data.Sqlite — z pamięci; potwierdzić odczytem rekordu seeda lub jednym testem.
- Port API dla e2e (`5078`) — z `api-client`; nie sprawdzono `launchSettings.json`.
- Reguła 06:00 przyjęta z planu (OpenWiki), nie weryfikowana ponownie.
