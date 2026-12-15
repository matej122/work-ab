# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: szkic zweryfikowany względem rzeczywistego kodu API i biblioteki `Rezerwo.Finance.Weeks`,
bez użycia narzędzia LSP. Weryfikacja: lektura `api/src/Rezerwo.Api/Rooms/*.cs`,
`api/tests/Rezerwo.Api.Tests/ApiFactory.cs` oraz odbicie (reflection) publicznego API
`api/lib/Rezerwo.Finance.Weeks.dll` w osobnym, tymczasowym projekcie konsolowym
(źródło DLL niedostępne w repo — tylko referencja binarna w
`api/src/Rezerwo.Api/Rezerwo.Api.csproj:8-10`).

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Pobierz bieżący czas z `TimeProvider`.
Wyznacz bieżący tydzień osobno w strefie czasowej każdego biura.
Zlicz potwierdzone rezerwacje, których początek przypada od początku tygodnia włącznie do końca tygodnia wyłącznie.

## Reguła tygodnia finansowego

Tydzień biurowy zaczyna się o 06:00 czasu lokalnego w poniedziałek i kończy przed
06:00 czasu lokalnego w następny poniedziałek, w strefie czasowej danego biura.
Liczone są potwierdzone rezerwacje według ich czasu rozpoczęcia (`starts_at_utc`).

Źródło: OpenWiki, strona `openwiki/week-policy.md`, sekcja „Finance week”.

## Co potwierdza kod (i gdzie plan się mylił)

- `RoomsController.List` (`RoomsController.cs:14-44`) już zwraca `IEnumerable<Room>`,
  filtruje `office_id`/`is_active=1` w SQL, a `equipment` w LINQ
  (`StringComparer.OrdinalIgnoreCase`) — te filtry nie wymagają zmian.
- `Room` (`RoomModels.cs:3-11`) to pozycyjny `record` konstruowany **wyłącznie** w
  `RoomsController.List`. `AdminRoomsController.Create`/`Update` (`AdminRoomsController.cs`)
  zwracają `{id}` albo `NoContent()`, a nie `Room`. Dodanie nowego pola na końcu rekordu
  nie zmieni więc odpowiedzi administracyjnych — wymaganie jest spełnialne tak, jak
  zakładał plan.
- Biblioteka `Rezerwo.Finance.Weeks` (`api/lib/Rezerwo.Finance.Weeks.dll`) nie ma źródeł w
  repo. Jej publiczne API sprawdziłem przez odbicie i wywołanie metod na przykładowych
  danych (Warszawa, Lizbona, Auckland, UTC; dzień 2026-12-14 = poniedziałek):
  - `DateOnly FinanceWeek.LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` —
    zwraca **lokalną datę kalendarzową** (`DateOnly`), **nie** „chwilę w UTC typu
    `DateTime`”, jak błędnie podawał oryginalny plan (krok 2).
  - `(DateTime, DateTime) FinanceWeek.Bounds(DateOnly day, TimeZoneInfo zone)` — zwraca
    początek i koniec tygodnia finansowego zawierającego podany dzień, **już zgodnie z
    regułą „poniedziałek 06:00 – kolejny poniedziałek 06:00”**. Zweryfikowane
    eksperymentalnie: dla dnia 2026-12-14 wynik to zawsze `2026-12-14T06:00:00` –
    `2026-12-21T06:00:00`, niezależnie od podanej strefy. Ta metoda w ogóle nie
    występowała w oryginalnym planie, mimo że dokładnie realizuje krok „wyznacz
    początek i koniec tygodnia” — nie trzeba tego liczyć ręcznie z `LocalDay`.
  - **Kluczowa poprawka:** wartości zwracane przez `Bounds` mają `DateTimeKind.Unspecified`
    i są czasem **lokalnym** (wall-clock) danej strefy, nie UTC — stąd identyczne
    „06:00:00” dla Warszawy, Lizbony, Auckland i UTC przy tym samym dniu. Oryginalny
    krok 3 planu („Użyj tych granic bez dodatkowego przeliczania strefy”) jest błędny:
    użycie wyniku `Bounds` wprost jako granic UTC do porównania z `starts_at_utc` da
    nieprawidłowe wyniki dla stref innych niż UTC (przesunięcie o offset strefy — dla
    Warszawy zimą o godzinę). Konieczne jest przeliczenie do UTC, analogicznie jak już
    robi to `RoomsController.Availability` (`RoomsController.cs:56-60`) dla granic dnia:
    `new DateTimeOffset(localDateTime, zone.GetUtcOffset(localDateTime)).ToUniversalTime()`.
  - `DateTimeOffset FinanceWeek.FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)` —
    już używana w `Availability`, poprawnie zwraca chwilę UTC (zweryfikowane: dla dnia
    2026-12-14 w Warszawie zwraca `2026-12-14 23:00 UTC`, czyli lokalną północ 15.12).
    Nie jest potrzebna do granic tygodnia.
- `TimeProvider` jest już wstrzykiwany i używany jako `time.GetUtcNow()` (zwraca
  `DateTimeOffset`) w `BookingService.cs` — ten sam wzorzec stosuje się w
  `RoomsController`.
- `ApiFactory.Clock` (`ApiFactory.cs:16-18`) to `FakeTimeProvider` z
  `Microsoft.Extensions.Time.Testing`, domyślnie ustawiony na `2026-12-01T09:00:00Z`.
  `Clock.AdjustTime` to standardowe API tej klasy — kryterium akceptacji jest wykonalne
  bez zmian.
- `RoomsController.List` obecnie **nie** pobiera strefy czasowej biura (w
  przeciwieństwie do `Availability`, która łączy `rooms` z `offices` po `time_zone`).
  Trzeba dodać analogiczny join/zapytanie o `offices.time_zone`, inaczej nie da się
  wyznaczyć granic tygodnia per sala.

## Poprawione kroki implementacji

1. Pobierz bieżący czas z `TimeProvider` (`time.GetUtcNow()` → `DateTimeOffset`).
2. Dołącz do zapytania o sale (lub wykonaj osobne zapytanie) `offices.time_zone` dla
   biur obecnych w wyniku, tak jak robi to `Availability` (`RoomsController.cs:50-53`).
3. Dla każdego biura rozwiąż strefę: `TimeZoneInfo.FindSystemTimeZoneById(zoneId)`.
4. Wywołaj `FinanceWeek.LocalDay(now, zone)` — zwraca lokalny dzień kalendarzowy
   (`DateOnly`), **nie** chwilę UTC.
5. Wywołaj `FinanceWeek.Bounds(day, zone)` — zwraca `(DateTime start, DateTime end)` w
   czasie **lokalnym** (`Kind=Unspecified`), już zgodnie z regułą tygodnia finansowego.
6. Przelicz `start` i `end` na UTC, tak jak `Availability` przelicza granice dnia:
   `new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime()`.
7. Zlicz potwierdzone rezerwacje (`status='confirmed'`) dla każdej sali, dla których
   `starts_at_utc >= startUtc AND starts_at_utc < endUtc` (początek włącznie, koniec
   wyłącznie).
8. Zachowaj aktywne sale bez pasujących rezerwacji — upewnij się, że brak dopasowanych
   rezerwacji daje licznik 0, a nie pominięcie sali z wyniku (np. zliczanie po stronie
   aplikacji po pobraniu wszystkich sal, zamiast `INNER JOIN`/`GROUP BY` na
   rezerwacjach, które wyrzuciłoby sale bez rezerwacji).
9. Dodaj pole (np. `weekly_booking_count`) na **końcu** rekordu `Room`
   (`RoomModels.cs:3-11`), żeby nie trzeba było zmieniać kolejności pozycyjnych
   argumentów w jedynym miejscu, gdzie `Room` jest konstruowany
   (`RoomsController.List`).
10. Zmapuj policzone wartości na nowe pole w `RoomsController.List`.

## Kryteria akceptacji

- Użyj `ApiFactory.Clock` i odizolowanych danych w SQLite.
- Ustaw zegar przez `Clock.AdjustTime` na chwilę wcześniejszą niż domyślna data w fabryce.
- Sprawdź odpowiedź HTTP jako JSON, bez użycia nowego typu odpowiedzi C#.
- Sprawdź Warszawę i Lizbonę w chwili przypadającej między granicami ich tygodni.
- Dodaj rezerwacje na obu granicach tygodnia: dokładnie o 06:00 czasu lokalnego w
  poniedziałek (początek) i dokładnie o 06:00 czasu lokalnego w następny poniedziałek
  (koniec), w strefie czasowej biura.
- Rezerwacja potwierdzona na początku tygodnia jest uwzględniona, a na końcu nie.
- Rezerwacja, która tylko nachodzi na tydzień, bo zaczęła się przed nim, jest wyłączona
  z licznika.
- Rezerwacja anulowana nie jest uwzględniona. Sala bez pasujących rezerwacji nadal
  pojawia się na liście z licznikiem zero.
- Stały zegar daje osobne granice tygodnia dla Warszawy i Lizbony.
- Nadal działają filtry `officeId` i `equipment`, drugi bez rozróżniania wielkości liter.
- Tylko `GET /rooms` zwraca nowe pole.
- Sprawdź dokładne identyfikatory sal i ich liczniki.
