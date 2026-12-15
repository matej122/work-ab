# REZ-101: Analiza wpływu (praca solo, bez podagentów)

Źródło zmiany: `.plans/REZ-101-with-lsp.md` — `GET /rooms` ma zwracać nowe pole
`weekly_booking_count` (int) dla każdej sali, liczone wg reguły tygodnia
finansowego: tydzień biurowy zaczyna się o **06:00 czasu lokalnego** w
poniedziałek i kończy przed 06:00 w następny poniedziałek, w strefie czasowej
biura; liczone są potwierdzone rezerwacje wg `starts_at_utc`.

Zakres sprawdzenia: `rezerwo-app` (api, web), `rezerwo-e2e`, `rezerwo-reports`.
Metoda: czytanie kodu i testów w jednym wątku, bez uruchamiania podagentów ani
LSP — weryfikacja ograniczona do treści plików, nie do uruchomienia API.

## rezerwo-app/api — wymaga zmian

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs:14-44` (`List`) — dziś zapytanie
  SQL pobiera tylko `rooms`, bez `JOIN offices`, więc nie zna strefy czasowej
  biura. `Availability` (linie 46-75) już to robi (`JOIN offices o ON
  o.id=r.office_id`, `FinanceWeek.LocalDay`/`FollowingMidnightUtc`) — to gotowy
  wzorzec do powielenia dla granic tygodnia. Rekord `Room` jest konstruowany
  tylko w tej metodzie (`List`), więc dodanie pola na końcu rekordu nie
  wycieka do innych tras.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` — `Room` to rekord pozycyjny
  bez pola tygodniowego; trzeba dodać `weekly_booking_count` jako ostatni
  parametr. `RoomRequest` i `Office` nie są używane do zwracania tego pola i
  nie wymagają zmian.
- `api/tests/Rezerwo.Api.Tests/` — brak dziś testów ze słowem „week”; nowy plik
  `WeeklyRoomCountTests.cs` nie modyfikuje istniejących testów, więc nie ma
  tu ryzyka regresji istniejących testów — tylko brak pokrycia, które plan ma
  dodać.

Luka w planie: plan nie precyzuje, czy zapytanie liczące rezerwacje ma być
jedno zapytanie grupujące per biuro/strefa, czy N+1 per sala — przy małej
liczbie biur to nieistotne wydajnościowo, ale warto to rozstrzygnąć przy
implementacji, bo różne biura mają różne granice tygodnia (nie da się policzyć
jedną wspólną parą granic dla wszystkich sal).

## rezerwo-app/web — brak wpływu

Grep po `week|tydz|weekly_booking_count|bookings_in_week` w całym `web/` nie
daje trafień. `web/packages/api-client/src/index.ts:48-76` (`mapRoom`) mapuje z
`ApiRoom` tylko pola, które zna (`id`, `name`, `office_id`/`officeId`,
`capacity`, `equipment`, `hourly_rate_minor`/`hourlyRateMinor`,
`is_active`/`isActive`) — nowe pole z API zostanie po prostu zignorowane,
TypeScript nie wymusza wyczerpującego mapowania obiektu źródłowego. UI,
wykresy i eksporty są poza zakresem REZ-101, co jest zgodne z obserwowanym
stanem kodu.

## rezerwo-e2e — jeden test wymaga aktualizacji, jedna fixture jest myląca

- `tests/api-rooms.spec.ts:13-23` — test asercji **dokładnego** zestawu kluczy
  obiektu `room` (`capacity, equipment, hourly_rate_minor, id, is_active, name,
  office_id`) przez `Object.keys(room).sort()`. Dodanie `weekly_booking_count`
  do `Room` złamie ten test natychmiast po wdrożeniu REZ-101 — niezależnie od
  wybranej godziny granicznej tygodnia. To jedyna luka testowa w `rezerwo-e2e`,
  którą zmiana złamie z pewnością; trzeba dodać `weekly_booking_count` do
  oczekiwanej listy jako część tego samego PR.
- `tests/fixtures/occupancy-response.ts` — fixture z polem `bookings_in_week: 1`
  i `occupancyAt = "2026-12-13T23:00:00Z"` (poniedziałek 00:00 czasu Warszawy).
  Dane w fixture (booking o 22:59:59Z i o 23:00:00Z, licznik=1) zakładają
  granicę tygodnia na **poniedziałek 00:00**, a nie 06:00 — sprzecznie z regułą
  tygodnia finansowego z planu REZ-101. Grep po użyciach `occupancy-response`
  w katalogu `tests/` nie znajduje żadnego pliku `.spec.ts`, który tę fixture
  importuje — dziś nic się nie wykonuje i nic nie zepsuje się realnie. To luka
  utajona: jeśli ktoś dopiero podłączy tę fixture do przyszłego testu
  endpointu „occupancy”, dostanie oczekiwania niezgodne z regułą finansową
  06:00.
- `tests/fixtures/recurring-booking.ts`, `tests/fixtures/dashboard-calendar.ts`
  — dotyczą UI kalendarza (`firstDayOfWeek: 1`, cykliczność), nie granicy
  liczenia rezerwacji. Brak wpływu.

## rezerwo-reports — rozbieżność reguł, niezależna od zakresu REZ-101

- `definicje.md:5-23` wprost definiuje tydzień jako „From Monday at 00:00
  through the end of Sunday” i deklaruje, że inne systemy pokazujące tę samą
  metrykę powinny dawać te same wyniki, pod nazwą pola `bookings_in_week`.
  To jest **inna** reguła (poniedziałek 00:00) niż reguła tygodnia finansowego
  z REZ-101 (poniedziałek 06:00), i inna nazwa pola (`bookings_in_week` vs
  `weekly_booking_count`).
- `raport_tygodniowy.py:_week_bounds` (linie 20-25) implementuje regułę
  „poniedziałek 00:00” z `definicje.md`, zgodnie z zapisem dokumentu.
- `tests/test_raport.py` ma co najmniej dwa testy, które wprost sprawdzają
  granicę 00:00, nie 06:00: `test_boundary_and_dst_week_end_are_local_boundaries`
  (linie 65-75, komentarz „Sunday 23:59:59 Warsaw is inside; Monday 00:00 is
  outside”) i `test_report_shows_new_week_at_0030_on_monday_office_time`
  (linie 43-54, licznik rośnie między 22:30 UTC a 23:30 UTC w niedzielę/
  poniedziałek — czyli dokładnie granica 00:00 czasu Warszawy). Dodatkowo
  `test_json_export_uses_bookings_in_week` (linia 91) zakłada nazwę pola
  `bookings_in_week`. Gdyby ktoś scalił regułę raportu z regułą finansową z
  REZ-101, te testy (i prawdopodobnie `test_report_uses_starts_not_created_at`,
  który też liczy granice przez `_week_bounds`) przestałyby przechodzić.
- `sql/office_utilization.sql:1-9` — `date_trunc('week', ... )` to ta sama
  rodzina reguł co raport (tydzień ISO od poniedziałku 00:00), nie reguła
  finansowa 06:00.
- `exports/rolling_activity.py`, `sql/data_freshness.sql` — okna kroczące
  7-dniowe względem „teraz”, nie granica tygodnia kalendarzowego. Brak wpływu.

REZ-101 w obecnym zakresie (tylko `api/src/Rezerwo.Api/Rooms`) **nie dotyka**
plików `rezerwo-reports` — żaden krok planu nie zmienia tego repozytorium.
Rozbieżność reguł i nazw pól jest więc dziś nieszkodliwa technicznie (dwa
oddzielne systemy, dwie oddzielne implementacje), ale jest luką dokumentacyjną:
`definicje.md` deklaruje zgodność międzysystemową, której REZ-101 nie
zachowuje. To wymaga decyzji biznesowej (czy `weekly_booking_count` z API i
`bookings_in_week` z raportu mają celowo być różnymi metrykami, czy to
przeoczenie) — nie jest to coś, co da się rozstrzygnąć samą analizą kodu.

## Podsumowanie — co zmienić i czego brakuje w testach

1. **Wymagane zmiany kodu**: `RoomsController.cs` (zapytanie + granice
   tygodnia per biuro), `RoomModels.cs` (`Room.weekly_booking_count`) — zgodnie
   z `.plans/REZ-101-changes.md`.
2. **Wymagana zmiana testu**: `rezerwo-e2e/tests/api-rooms.spec.ts` — dodać
   `weekly_booking_count` do listy oczekiwanych kluczy, w tym samym PR co
   zmiana API (inaczej e2e czerwone od razu po merge).
3. **Luka testowa do zaadresowania lub świadomego pozostawienia**: fixture
   `occupancy-response.ts` koduje regułę 00:00, niezgodną z regułą finansową;
   nieużywana dziś, ale myląca dla przyszłych testów endpointu occupancy —
   warto dodać komentarz lub poprawić fixture przy okazji, albo jawnie
   odnotować że dotyczy innej, przyszłej funkcji.
4. **Poza zakresem tego PR, ale do odnotowania**: `rezerwo-reports` używa innej
   reguły tygodnia (00:00) i innej nazwy pola (`bookings_in_week`) niż API po
   REZ-101 (06:00, `weekly_booking_count`), wbrew deklaracji spójności w
   `definicje.md`. Nie blokuje wdrożenia REZ-101, ale to rozbieżność, którą
   ktoś powinien świadomie zaakceptować lub zgłosić do wyjaśnienia.

## Założenia i ograniczenia tej analizy

- Nie uruchamiałem API, testów ani LSP — wnioski oparte wyłącznie na lekturze
  kodu i plików planu.
- Nie sprawdzałem historii commitów `rezerwo-reports` ani `rezerwo-e2e` pod
  kątem tego, czy rozbieżność reguł 00:00 vs 06:00 była świadoma.
- Nie modyfikowałem żadnych plików — to wyłącznie analiza wpływu.
