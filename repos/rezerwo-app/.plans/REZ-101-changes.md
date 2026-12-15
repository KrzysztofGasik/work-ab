# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController` (`RoomsController(Db db, TimeProvider time)`). Dodaj `JOIN offices` i `time_zone` do zapytania i projekcji `RoomRow`. Dla każdej strefy: `local = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone)`; `day = DateOnly.FromDateTime(local.DateTime.AddHours(-6))` (pon. przed 06:00 → poprzedni tydzień; nie `FinanceWeek.LocalDay`); `(start, endExclusive) = FinanceWeek.Bounds(day, zone)` — zwraca **lokalne** `DateTime` (`Unspecified`) pon. 06:00 → pon. 06:00. Przelicz obie granice osobno przez `TimeZoneInfo.ConvertTimeToUtc(x, zone)` (nie `start + 7 dni` — zmiana czasu) i porównaj z `starts_at_utc` (początek włącznie, koniec wyłącznie). Źródło reguły: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week`. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia (poniedziałek 06:00 lokalnie), rezerwację w poniedziałek 05:59 lokalnie, zegar w poniedziałek przed 06:00 (np. `2026-11-30T05:30Z`: WAW już nowy tydzień, LIS jeszcze poprzedni), tydzień ze zmianą czasu (koniec przeliczony osobno), anulowane rezerwacje, liczniki zerowe i oba filtry sal.
