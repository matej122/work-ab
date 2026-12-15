# REZ-101: Wspólna mapa wpływu (analiza równoległa, 3 podagenty)

Metodologia: trzy niezależne podagenty ogólnego przeznaczenia, każdy z własnym,
świeżym kontekstem (bez dostępu do wcześniejszej analizy `.plans/REZ-101-impact.md`),
po jednym na repozytorium: `rezerwo-app` (api+web), `rezerwo-e2e`, `rezerwo-reports`.
Każdy dostał ten sam opis reguły tygodnia finansowego z `.plans/REZ-101-with-lsp.md`
(poniedziałek 06:00 lokalnie – następny poniedziałek 06:00 lokalnie, wyłącznie na
końcu, wg `starts_at_utc`, i realne API `FinanceWeek.LocalDay`/`Bounds` zweryfikowane
tam przez LSP/reflection). Zadanie było tylko do odczytu — żaden kod nie został
zmieniony. Poniżej synteza trzech raportów plus jedna weryfikacja wykonana przeze
mnie po otrzymaniu raportów (oznaczona niżej).

## Zależności

- **rezerwo-app/api**: `Room` (`api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11`) to
  pozycyjny rekord konstruowany wyłącznie w `RoomsController.List`
  (`RoomsController.cs:14-44`); `AdminRoomsController` nie konstruuje `Room`, więc
  trasy administracyjne są bezpieczne. `FinanceWeek.Bounds` (granice tygodnia) nie
  jest dziś nigdzie wywoływane w `api/src` — dziś używane jest tylko
  `LocalDay`/`FollowingMidnightUtc` do granic **dnia** w `Availability`. Prywatna
  projekcja Dapper `RoomRow` (`RoomsController.cs:78-86`) będzie wymagała
  rozszerzenia o `time_zone`.
- **rezerwo-app/web**: osobny, ręcznie utrzymywany typ `ApiRoom`/`Room` i funkcja
  `mapRoom` w `web/packages/api-client/src/index.ts` jawnie wymieniają pola z API —
  `weekly_booking_count` dziś tam nie istnieje. Front nie zepsuje się (dodatkowe
  pole API jest po prostu ignorowane), ale jeśli UI ma kiedyś pokazać licznik,
  to osobna zmiana poza zakresem REZ-101.
- **Weryfikacja nazwy pola w JSON (wykonana przeze mnie, nie przez podagenta)**:
  w `api/src/Rezerwo.Api` nie ma żadnej konfiguracji `JsonNamingPolicy` /
  `AddJsonOptions` (grep bez trafień), a właściwości `Room` są już dziś zapisane
  dosłownie jako `snake_case` w C# (`office_id`, `hourly_rate_minor`, `is_active`).
  To znaczy, że serializacja nie przechodzi przez żadną transformację camelCase —
  pole dodane jako `weekly_booking_count` w rekordzie wyjdzie w JSON dokładnie pod
  tą nazwą. Wątpliwość zgłoszona przez podagenta rezerwo-app („czy nie wyjdzie jako
  `weeklyBookingCount`”) jest więc rozstrzygnięta: nazwa z planu jest poprawna.
- **rezerwo-e2e**: tylko `tests/api-rooms.spec.ts` dotyka kontraktu `GET /rooms`.
  Wszystkie fixture'y w `tests/fixtures/` i `tests/support/` są dziś martwym kodem —
  żaden `.spec.ts` ich nie importuje (potwierdzone grepem po `import`).
- **rezerwo-reports**: logika granicy tygodnia jest zduplikowana niezależnie w
  trzech miejscach — Python (`raport_tygodniowy.py`), SQLite (`manager_digest.sql`)
  i Postgres (`office_utilization.sql`) — bez wspólnego źródła prawdy. Dziś dają
  spójny wynik (wszystkie tną tydzień o północy), ale to osobne implementacje tej
  samej reguły, podatne na rozjazd.
- **Rdzeń problemu międzyrepo**: `rezerwo-reports/definicje.md` definiuje tydzień
  jako „poniedziałek 00:00 – koniec niedzieli” i wprost wymaga, by inne systemy
  dawały ten sam wynik pod nazwą pola `bookings_in_week`. Reguła tygodnia
  finansowego z REZ-101 (poniedziałek 06:00) jest z tym sprzeczna — zarówno co do
  godziny granicznej (różnica 6h na obu końcach tygodnia), jak i nazwy pola
  (`weekly_booking_count` vs `bookings_in_week`). To nie jest problem jednego
  repozytorium — to rozjazd dwóch udokumentowanych źródeł reguły tygodnia.

## Miejsca wymagające zmian (plik:linia — symbol — powód)

### rezerwo-app
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` — `record Room` — dodać
  `weekly_booking_count` jako ostatnie pole pozycyjne.
- `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` — konstruktor
  `RoomsController(Db db)` — rozszerzyć o `TimeProvider`, zgodnie z regułą
  `api/AGENTS.md` ("Inject domain time through TimeProvider").
- `api/src/Rezerwo.Api/Rooms/RoomsController.cs:14-44` — `List` — JOIN z
  `offices.time_zone` (wzorem `Availability:50-51`), policzenie rezerwacji per
  sala w granicach tygodnia finansowego, zmapowanie nowego pola.
- `api/src/Rezerwo.Api/Rooms/RoomsController.cs:78-86` — `RoomRow` — rozszerzyć
  projekcję o `time_zone`.
- `web/packages/api-client/src/index.ts` (`ApiRoom`, `Room`, `mapRoom`,
  `sampleRooms`) — do rozważenia/udokumentowania jako świadomie poza zakresem,
  jeśli UI ma docelowo pokazać licznik.

### rezerwo-e2e
- `tests/api-rooms.spec.ts:14-22` — `expect(Object.keys(room).sort()).toEqual([...])`
  — zamknięta lista pól bez `weekly_booking_count`; złamie się natychmiast po
  dodaniu pola, wymaga aktualizacji jako część tej samej zmiany.

### rezerwo-reports
- `raport_tygodniowy.py:20-25` (`_week_bounds`) — granica 00:00 zamiast 06:00,
  **jeśli** zapadnie decyzja o ujednoliceniu reguł.
- `sql/manager_digest.sql:1-3` (wyliczenie `date_from`) — ta sama zmiana.
- `sql/office_utilization.sql:3` (`date_trunc('week', ...)`) — to samo.
- `definicje.md:5-11` i `README.md` — opis reguły i nazwa pola — do aktualizacji,
  jeśli decyzja o ujednoliceniu zapadnie.
- Żadna z powyższych zmian w `rezerwo-reports` **nie jest częścią zakresu REZ-101**
  wg planu (`.plans/REZ-101.md` wyklucza raporty/eksporty) — wymieniam je jako
  potencjalny przyszły dług, nie jako zadanie do wykonania teraz.

## Luki w testach

### rezerwo-app
- Brak pliku `WeeklyRoomCountTests.cs` (zaplanowany, jeszcze nie istnieje).
- `HttpSmokeTests.cs` sprawdza dla `/rooms` tylko kod 200, nie treść pola.
- Brak testu granicy DST dla tygodnia (`ApiFactory.Clock` domyślnie ustawiony na
  `2026-12-01T09:00:00Z`, czyli zimę — nie testuje przejścia czasu letni/zimowy
  w kontekście granicy 06:00).
- Brak testu izolacji liczników między salami tego samego biura.

### rezerwo-e2e
- Brak testu obu granic tygodnia (06:00 włącznie na początku, wyłącznie na końcu).
- Brak testu rezerwacji anulowanej, sali bez rezerwacji (licznik 0), wielu stref
  czasowych (Warszawa vs Lizbona) w kontekście `weekly_booking_count`, DST.
- Brak testu, że licznik współgra z filtrami `officeId`/`equipment`.
- Brak testu regresji kontraktu innych tras (admin/dostępność) potwierdzającego
  brak zmiany ich odpowiedzi.

### rezerwo-reports
- Brak testu porównującego/synchronizującego regułę raportu z regułą API — zero
  wspólnego źródła prawdy, zero testu kontraktowego między repozytoriami.
- `test_json_export_uses_bookings_in_week` (`tests/test_raport.py:91-98`) testuje
  tylko wewnętrzny eksport, nie zgodność z API.
- Testy, które **złamałyby się**, gdyby ktoś ujednolicił regułę do 06:00:
  `test_report_shows_new_week_at_0030_on_monday_office_time` (linie 43-54) i
  `test_boundary_and_dst_week_end_are_local_boundaries` (linie 65-75) — oba wprost
  zakładają granicę 00:00.
- `exports/rolling_activity.py` i `sql/data_freshness.sql` potwierdzone jako okna
  kroczące względem „teraz”, niezależne od granicy tygodnia kalendarzowego — brak
  wpływu, brak luki.

## Przypuszczenia (nieoznaczone jako pewne, nie zweryfikowane przeze mnie poza punktem o JSON)

- rezerwo-e2e: `occupancy-response.ts` (pole `bookings_in_week`, granica
  poniedziałek 00:00) i `admin-kpi.json` (`nextGroupAt` o północy) to prawdopodobnie
  porzucone/wcześniejsze koncepcje licznika tygodniowego z inną regułą — podagent
  nie sprawdzał historii commitów, więc to przypuszczenie, nie fakt.
  Fixture'y nieważne, bo martwe/niepodłączone do żadnego testu.
  Nie badano, czy DST testy istnieją gdziekolwiek indziej w e2e poza tym kontraktem.
- rezerwo-app: brak pewności, czy UI (`web/apps/booking`, `web/apps/admin`) ma
  wymóg wyświetlenia `weekly_booking_count` — podagent nie czytał tych plików w
  całości, tylko grepował po słowie „week”/„tydzień”.
- rezerwo-app: nie sprawdzano treści migracji SQL (`001_init.up.sql`,
  `002_billing.up.sql`) — założono istnienie kolumn `starts_at_utc`, `ends_at_utc`,
  `status`, `offices.time_zone` na podstawie istniejącego kodu `Availability`.
- rezerwo-reports: nie sprawdzano, skąd pochodzi kolumna `booking_day_local`
  używana w `manager_digest.sql`/`room_history.sql` (czy już zawiera jakieś
  przesunięcie o godziny) — podagent zakłada, że to zwykła data kalendarzowa w
  strefie biura, bez potwierdzenia źródła.
- Żaden z trzech podagentów nie oceniał, czy rozjazd reguł 06:00 vs 00:00 jest
  świadomym podziałem na dwie różne metryki biznesowe, czy przeoczeniem — to
  decyzja produktowa, poza zakresem analizy technicznej.
