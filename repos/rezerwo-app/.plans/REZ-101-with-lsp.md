# REZ-101: Tygodniowa liczba rezerwacji sal — plan zweryfikowany z kodem (LSP)

Status: szkic poprawiony po weryfikacji `.plans/REZ-101.md` i `.plans/REZ-101-changes.md` z kodem.
Symbole C# sprawdzone przez `docker compose -f ../../compose.yml exec -T dotnet csharp-definition` (LSP w kontenerze `dotnet`), reszta przez odczyt plików.
Reguła tygodnia i decyzje uczestnika (pon. 06:00 wg OpenWiki, nazwa `weekly_booking_count`) przejęte z planu bez zmian — nie weryfikowano ich ponownie w OpenWiki.

## Zakres

- `GET /rooms` (`RoomsController.List`) zwraca dla każdej sali `weekly_booking_count` (liczba całkowita).
- Aktywne sale bez pasujących rezerwacji zostają na liście z wartością `0`.
- Filtry `officeId` i `equipment` (ten drugi bez rozróżniania wielkości liter) działają jak dziś.
- Bez zmian: `GET /rooms/{id}/availability`, `admin/rooms`, pozostałe trasy, UI, wykresy, eksport, raporty.

## Reguła tygodnia (z planu, źródło: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week`)

- Początek: poniedziałek 06:00 czasu lokalnego biura (włącznie); koniec: następny poniedziałek 06:00 (wyłącznie).
- Strefa czasowa per biuro (`offices.time_zone`).
- Liczymy rezerwacje `status='confirmed'` po `starts_at_utc`.

## Wyniki weryfikacji

| # | Twierdzenie planu | Stan w kodzie | Dowód | Wpływ |
|---|---|---|---|---|
| 1 | `List` zwraca typ `Room` | Potwierdzone. `Room` to `public sealed record` (pozycyjny, snake_case). Jedyne `new Room(` w API: `RoomsController.List`. | LSP: `Rooms/RoomModels.cs:3`; grep `new Room(` | Dodanie parametru do rekordu nie dotyka innych tras. |
| 2 | „Pobierz strefę czasową biura przez projekcję `RoomRow`” | `RoomRow` istnieje, ale jest `file sealed record` w `RoomsController.cs` i **nie ma** `time_zone`. Zapytanie `List` nie robi JOIN do `offices`. | LSP: `Rooms/RoomsController.cs:78` | Trzeba dodać `JOIN offices` i pole `time_zone` do `RoomRow`. Plan zakładał to niejawnie — doprecyzowano. |
| 3 | Wstrzyknąć `TimeProvider` do `RoomsController` | Konstruktor dziś: `RoomsController(Db db)`. `TimeProvider` zarejestrowany jako singleton (`Program.cs:10`), w testach podmieniany na `FakeTimeProvider` (`ApiFactory.cs:26-27`). | LSP: `RoomsController.cs:11`; odczyt `Program.cs`, `ApiFactory.cs` | Potwierdzone, wykonalne. |
| 4 | `FinanceWeek.LocalDay(DateTimeOffset, TimeZoneInfo) -> DateOnly`, `FollowingMidnightUtc(DateOnly, TimeZoneInfo) -> DateTimeOffset` | Potwierdzone sygnatury. | LSP (zdekompilowane `Rezerwo.Finance.Weeks.FinanceWeek`) | Decyzja „nie używać `FinanceWeek`” pozostaje słuszna (brak godziny w `DateOnly`). |
| 5 | `Bounds(DateOnly, TimeZoneInfo) -> (DateTime, DateTime)` | LSP potwierdza parametry (`metody`); **typu zwracanego nie potwierdzono** (brak użycia w kodzie, LSP podaje tylko definicje z miejsca użycia). | LSP `metody` | Bez wpływu — `Bounds` nie jest używane. |
| 6 | `ApiFactory.Clock` + `Clock.AdjustTime` | `ApiFactory.Clock` to `FakeTimeProvider`, domyślnie `2026-12-01T09:00:00Z` (wtorek). `FakeTimeProvider` ma `AdjustTime`, `SetUtcNow`, `Advance`. | LSP: `ApiFactory.cs:16` → `FakeTimeProvider` | Cofnięcie zegara wymaga `AdjustTime` (`SetUtcNow` w tył rzuca wyjątek — wg dokumentacji Microsoft, nie sprawdzone w tym repo). |
| 7 | „Odizolowane dane w SQLite” | Każda `ApiFactory` ma własny plik `rezerwo-testing-<guid>.db`; migracja i **seed** uruchamiają się przy starcie hosta (`Program.cs:30-35`) z czasem z `TimeProvider`. | odczyt `ApiFactory.cs`, `SqliteExtensions.SeedAsync` | **Brak w planie:** seed tworzy 20 potwierdzonych rezerwacji na dni `now+1..now+5` (09–15 UTC) dla sal 1–5. Wpływa na „dokładne liczniki”. |
| 8 | Rezerwacje testowe na granicach (pon. 06:00 lokalnie, 05:59) | `POST /bookings` odrzuci je: reguła 3 (godziny 08:00–20:00) i reguła 2 (start ≥ now+30 min). | `zlote-reguly.md`; `BookingService.cs` | **Brak w planie:** dane graniczne trzeba wstawić bezpośrednio do SQLite przez `app.Services.GetRequiredService<Db>().Open()` + Dapper (`Db` jest `public`, Dapper dostępny przez referencję projektu). |
| 9 | Porównanie z `starts_at_utc` | Kolumna `TEXT`. Istniejące zapytania (`Availability`, `BookingService`) porównują ją z parametrem `DateTime` UTC; zapis także z `DateTime`/`DateTimeOffset`→`UtcDateTime` (handler w `Db.cs:110-129`). | odczyt `Db.cs`, `RoomsController.cs:63-73` | Przekazywać granice jako `DateTime` UTC (`.UtcDateTime`), tak jak w `Availability` — ten sam format tekstu, porównanie leksykalne działa. |
| 10 | „Tylko `GET /rooms` zwraca nowe pole” | `AdminRoomsController` zwraca typy anonimowe, `Availability` — `object`. | odczyt plików | Potwierdzone. |
| 11 | (brak w planie) Kontrakt w e2e | `../rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza **dokładny** zestaw kluczy sali (7 pól). | odczyt pliku | **Złamie się.** Trzeba zaktualizować oczekiwaną listę o `weekly_booking_count` (świadoma zmiana kontraktu, nie ukrywanie regresji). |
| 12 | (brak w planie) Frontend | `web/packages/api-client/src/index.ts` mapuje tylko znane pola, ignoruje nadmiarowe. | odczyt pliku | Bez zmian w `web`. |
| 13 | `OccupancyWindow` liczy od pon. 00:00 | Potwierdzone (`ForOffice(DateTimeOffset, TimeZoneInfo)`, `.Date` → 00:00). | odczyt `Rooms/OccupancyWindow.cs` | Nie reużywać; ujednolicenie poza zakresem (jak w planie). Wzorzec (statyczna czysta funkcja + test jednostkowy) warto powielić — patrz krok 2. |

## Kroki implementacji (poprawione)

1. **`RoomModels.cs`** — dodaj na końcu rekordu `Room` parametr `int weekly_booking_count`. Nie zmieniaj `Office` ani `RoomRequest`.
2. **Nowy `Rooms/FinanceWeekWindow.cs`** (rekomendacja, analogicznie do `OccupancyWindow`): `static (DateTime StartUtc, DateTime EndUtc) ForOffice(DateTimeOffset now, TimeZoneInfo zone)`.
   - `local = TimeZoneInfo.ConvertTime(now, zone).DateTime`.
   - `start = local.Date.AddDays(-((7 + (int)local.DayOfWeek - 1) % 7)).AddHours(6)`; jeśli `start > local` → `start = start.AddDays(-7)` (poniedziałek przed 06:00 = poprzedni tydzień).
   - `end = start.AddDays(7)` (lokalnie).
   - Każdą granicę osobno: `TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(x, DateTimeKind.Unspecified), zone)` — tydzień ze zmianą czasu ma 167 h lub 169 h. Pon. 06:00 nigdy nie wypada w godzinie przejścia (przejścia w Europe/Warsaw i Europe/Lisbon są w niedzielę w nocy), więc brak wyjątku o nieprawidłowym czasie.
   - Uzasadnienie wydzielenia: przypadki brzegowe (DST, pon. 05:59) testowalne bez HTTP i bazy; kontroler zostaje cienki. Alternatywa (logika w kontrolerze) — mniej plików, ale DST testowalny tylko przez HTTP.
3. **`RoomsController.cs`**:
   - Konstruktor: `RoomsController(Db db, TimeProvider time)`.
   - Zapytanie: `SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,r.is_active,o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1`; dodaj `string time_zone` na końcu `RoomRow` (kolejność kolumn w `SELECT` = kolejność parametrów rekordu; Dapper dopasowuje konstruktor po kolejności i nazwach).
   - `now = time.GetUtcNow()`; dla każdej odrębnej strefy: `FinanceWeekWindow.ForOffice(now, TimeZoneInfo.FindSystemTimeZoneById(zone))`.
   - Liczniki jednym zapytaniem na strefę (dziś 2 biura → 2 zapytania, bez N+1 per sala): `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND room_id IN @ids AND starts_at_utc >= @start AND starts_at_utc < @end GROUP BY room_id`, granice jako `DateTime` UTC.
   - Mapowanie: `counts.GetValueOrDefault(id, 0)` → `weekly_booking_count`. Filtr `equipment` bez zmian.
4. **`../rezerwo-e2e/tests/api-rooms.spec.ts`** — dopisz `"weekly_booking_count"` do posortowanej listy kluczy (po `"office_id"`).

## Testy

**Jednostkowe — `api/tests/Rezerwo.Api.Tests/FinanceWeekWindowTests.cs`** (jeśli przyjęto krok 2):
- Warszawa i Lizbona, zegar w środku tygodnia → zimą start = pon. 05:00 UTC (WAW) / 06:00 UTC (LIS).
- Pon. 05:59:59 lokalnie → granice poprzedniego tygodnia; pon. 06:00:00 → bieżącego (`previous.End == current.Start`).
- Tydzień ze zmianą czasu (tydzień od pon. 2026-10-19 06:00, Warszawa; zmiana czasu 25.10) → `End - Start` = 169 h.

**HTTP — `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`**:
- Kolejność: `new ApiFactory()` → `app.Clock.AdjustTime(...)` → `app.CreateClient()` (seed używa już ustawionego zegara) → wstaw rezerwacje przez `Db.Open()` → `GET /rooms` jako `JsonElement[]`.
- Uwaga na seed: przy zegarze w środku tygodnia sale 1–5 dostają do 4 rezerwacji z seeda na dni `now+1..now+5`. Wybierz chwilę, dla której seed jest przewidywalny, np. **pon. 2026-11-30T04:30:00Z** (05:30 WAW, 04:30 LIS — oba przed 06:00, więc tydzień = 23.11 06:00 → 30.11 06:00, a seed od 1.12 jest poza nim), albo jawnie dolicz seed do oczekiwanych wartości.
- Przypadki (każdy jako osobny test, dokładne `id` → `weekly_booking_count`):
  - rezerwacja na początku tygodnia (pon. 06:00 lokalnie) liczona; na końcu (następny pon. 06:00) nie;
  - pon. 05:59 lokalnie → nie liczona (poprzedni tydzień);
  - zaczęta przed tygodniem, kończąca się w nim → nie liczona;
  - `status='cancelled'` → nie liczona;
  - sala bez rezerwacji → `0` i obecna na liście; nieaktywna sala 6 (Bzura) nadal nieobecna;
  - ta sama chwila UTC → różne granice dla Warszawy i Lizbony (przy zegarze `2026-11-30T04:30Z` oba biura są w tygodniu 23.11–30.11; rezerwacja `2026-11-30T05:30Z`: dla WAW = 06:30 lokalnie → już następny tydzień → **nie** liczona, dla LIS = 05:30 lokalnie → jeszcze bieżący → liczona). Mocniejszy wariant: zegar `2026-11-30T05:30Z`, gdy WAW jest już w nowym tygodniu, a LIS jeszcze w starym;
  - `?officeId=2` i `?equipment=TABLICA` zwracają właściwe sale z licznikami.
- `HttpSmokeTests` bez zmian (powinien przejść).

## Ryzyka i otwarte kwestie

- Rozjazd z raportem (`../rezerwo-reports/definicje.md`: pon. 00:00, pole `bookings_in_week`) — świadoma decyzja uczestnika; osobne zgłoszenie (jak w planie).
- Granica 06:00 w praktyce nie dotyczy poprawnych rezerwacji (godziny pracy 08:00–20:00), ale chroni przed danymi spoza reguł (np. import, seed).
- Typ zwracany `FinanceWeek.Bounds` niezweryfikowany przez LSP — nieużywany.
- Weryfikacja: `./check.sh api` oraz testy e2e w `../rezerwo-e2e` po zmianie kontraktu.
