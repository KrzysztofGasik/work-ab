# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Przelicz `now` na czas lokalny strefy biura (nie używaj `FinanceWeek.LocalDay` — zwraca `DateOnly` bez godziny). Początek tygodnia = ostatni poniedziałek 06:00 czasu lokalnego ≤ lokalne `now`; koniec = początek + 7 dni (06:00 lokalnie). Każdą granicę przelicz osobno na UTC (`TimeZoneInfo.ConvertTimeToUtc`) i porównaj z `starts_at_utc` (początek włącznie, koniec wyłącznie). Źródło reguły: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week`. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia (poniedziałek 06:00 lokalnie), rezerwację w poniedziałek 05:59 lokalnie, zegar w poniedziałek przed 06:00, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
