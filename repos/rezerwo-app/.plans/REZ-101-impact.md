# REZ-101: Mapa zależności zmiany początku tygodnia

Zakres sprawdzenia: `rezerwo-app` (api, web), `rezerwo-e2e`, `rezerwo-reports`.
Zmiana źródłowa: reguła tygodnia finansowego z `.plans/REZ-101.md` /
`.plans/REZ-101-with-lsp.md` — tydzień biurowy zaczyna się o **06:00 czasu
lokalnego w poniedziałek** i kończy przed 06:00 w następny poniedziałek
(zweryfikowane przez LSP/reflection na `FinanceWeek.Bounds`, źródło reguły:
OpenWiki `week-policy.md`, sekcja „Finance week”).

Nie zmieniałem kodu — tylko czytałem pliki.

## Ustalenia (potwierdzone czytaniem kodu)

### rezerwo-app/api

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs:14-44` (`List`) — tu trafi nowe
  pole `weekly_booking_count`, zgodnie z planem. Obecnie nie pobiera strefy
  czasowej biura (w przeciwieństwie do `Availability`, `RoomsController.cs:46-75`,
  która już łączy `rooms` z `offices.time_zone` i przelicza granice na UTC przez
  `FinanceWeek.LocalDay`/`FollowingMidnightUtc`). Granice tygodnia trzeba będzie
  liczyć per biuro/strefa, analogicznie.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs` — `Room` to rekord pozycyjny
  konstruowany wyłącznie w `RoomsController.List`; dodanie pola na końcu nie
  wycieka do tras administracyjnych (`AdminRoomsController` zwraca `{id}` albo
  `NoContent()`, nie `Room`).
- `api/tests/Rezerwo.Api.Tests/` — brak dziś jakichkolwiek testów ze słowem
  „week” — `WeeklyRoomCountTests.cs` z planu to całkiem nowy plik, nie modyfikuje
  istniejących testów.

### rezerwo-app/web

- Brak jakichkolwiek wystąpień „week”/„tydzień” w `web/` (wyszukiwanie bez
  trafień). Zgodne z planem: UI jest poza zakresem REZ-101 i nie jest dotknięte
  zmianą reguły tygodnia.

### rezerwo-e2e

- `tests/api-rooms.spec.ts:13-23` — test asercji **dokładnego** zestawu kluczy
  obiektu `room` zwracanego przez `GET /rooms` (`capacity, equipment,
  hourly_rate_minor, id, is_active, name, office_id`), **bez**
  `weekly_booking_count`. To się zepsuje w chwili dodania nowego pola do `Room`
  — niezależnie od tego, jaką dokładnie godzinę graniczną tygodnia przyjmie
  implementacja. Ten test trzeba będzie zaktualizować jako część zmiany
  REZ-101 (dodać `weekly_booking_count` do oczekiwanej listy kluczy).
- `tests/fixtures/occupancy-response.ts` — fixture z polem
  `bookings_in_week: 1` i granicą `occupancyAt = "2026-12-13T23:00:00Z"`
  (= poniedziałek 00:00 czasu Warszawy). Booking na `22:59:59Z` (niedziela
  23:59:59 Warszawa) jest w danych źródłowych, a booking na `23:00:00Z`
  (poniedziałek 00:00:00 Warszawa) też — i fixture zakłada
  `bookings_in_week: 1`, czyli liczy granicę tygodnia na **poniedziałek 00:00
  czasu lokalnego**, a nie 06:00. To jest wprost sprzeczne z regułą tygodnia
  finansowego z planu REZ-101. **Nie znalazłem żadnego pliku `.spec.ts`, który
  importuje tę fixture** (`occupancy-response.ts` nie jest referencjonowany w
  żadnym teście w repo) — więc dziś nic realnie się nie wykona/nie zepsuje, ale
  fixture dokumentuje regułę „poniedziałek 00:00”, niezgodną z regułą, którą ma
  wdrożyć REZ-101. Jeśli ktoś dopiero podłączy tę fixture do testu
  (np. przyszły test endpointu obłożenia/occupancy), dostanie błędne oczekiwania
  względem reguły finansowej.
- `tests/fixtures/recurring-booking.ts`, `tests/fixtures/dashboard-calendar.ts`
  — dotyczą UI kalendarza (`firstDayOfWeek: 1`, cykliczność cotygodniowa).
  Nie dotyczą liczenia rezerwacji ani granicy 06:00 vs 00:00 — to tylko dzień
  startu tygodnia kalendarzowego w widoku UI (poniedziałek jako pierwszy dzień
  siatki), niezwiązane z regułą finansową zliczania. Brak wpływu.

### rezerwo-reports

- `definicje.md` — **wprost definiuje** tydzień jako „From Monday at 00:00
  through the end of Sunday” (sekcja „Week”), i deklaruje, że pole
  `bookings_in_week` ma być spójne między raportem a innymi systemami
  („Other systems that show these same figures should give the same
  results” / „Field name in other systems… name it `bookings_in_week`”).
  Reguła tygodnia finansowego z REZ-101 (poniedziałek 06:00) jest **inna**
  niż ta definicja (poniedziałek 00:00) i nazwa pola w planie REZ-101 to
  `weekly_booking_count`, nie `bookings_in_week`. To jest rozbieżność
  między dwoma udokumentowanymi źródłami reguły tygodnia (OpenWiki
  „Finance week” vs `rezerwo-reports/definicje.md`).
- `raport_tygodniowy.py:_week_bounds` (linie 20-25) — implementuje regułę z
  `definicje.md`: `datetime.combine(monday, time.min, ...)` czyli poniedziałek
  **00:00** lokalnie, nie 06:00. Funkcja `rows_for_report` liczy
  `start <= booking < end` z tymi granicami.
- `tests/test_raport.py` — kilka testów opiera się wprost na granicy
  poniedziałek 00:00 lokalnego czasu Warszawy:
  - `test_boundary_and_dst_week_end_are_local_boundaries` (linie 65-75):
    komentarz „Sunday 23:59:59 Warsaw is inside; Monday 00:00 is outside” —
    sprawdza dokładnie granicę 00:00, nie 06:00.
  - `test_report_shows_new_week_at_0030_on_monday_office_time` (linie 43-54):
    nazwa testu i asercje wprost zakładają, że nowy tydzień zaczyna się o
    00:00/00:30 czasu Warszawy, nie o 06:00.
  Gdyby te testy lub ta implementacja miały zostać ujednolicone z regułą
  finansową z REZ-101, złamałyby się właśnie te dwa testy (i prawdopodobnie
  `test_report_uses_starts_not_created_at`, który też liczy granice od
  `requested_day` przez `_week_bounds`).
- `sql/office_utilization.sql` — `date_trunc('week', starts_at_utc AT TIME ZONE
  office_time_zone)` — to też reguła „tydzień ISO zaczyna się w poniedziałek
  00:00”, ta sama rodzina co `raport_tygodniowy.py`, nie reguła finansowa
  06:00.
- `exports/rolling_activity.py` i `sql/data_freshness.sql` — okna kroczące
  7-dniowe względem „teraz” (`now - 7 days <= captured_at < now`,
  `datetime('now', '-7 days')`), nie granica tygodnia kalendarzowego. Brak
  wpływu zmiany początku tygodnia.

## Przypuszczenia (niepotwierdzone czytaniem kodu)

- Nie sprawdzałem, czy istnieje osobny endpoint „occupancy” w API, do którego
  pasowałaby fixture `occupancy-response.ts` — w obecnym stanie repo
  `rezerwo-app/api` nie znalazłem trasy zwracającej `bookings_in_week` ani
  `source_bookings`; przypuszczam, że to fixture przygotowana z wyprzedzeniem
  na przyszłą funkcję, a nie odzwierciedlenie istniejącego kontraktu.
  Nie weryfikowałem tego przez uruchomienie API ani przez LSP.
- Nie oceniałem, czy rozbieżność nazw pól (`weekly_booking_count` w API vs
  `bookings_in_week` w raporcie) i rozbieżność reguł (06:00 vs 00:00) jest
  zamierzonym podziałem na dwie różne metryki, czy przeoczeniem — to wymaga
  decyzji biznesowej/produktowej, nie tylko technicznej, i nie było w zakresie
  tego sprawdzenia.
- Nie przeszukiwałem historii commitów `rezerwo-reports` ani `rezerwo-e2e`
  pod kątem tego, czy `definicje.md` lub granica 00:00 były świadomie przyjęte
  jako odrębna reguła „raportowa”, inna od reguły „finansowej” API.
