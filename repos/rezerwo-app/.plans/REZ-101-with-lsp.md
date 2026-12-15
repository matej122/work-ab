# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem i LSP)

Status: szkic, zweryfikowany względem rzeczywistego API `FinanceWeek` (LSP C# + reflection na
`api/lib/Rezerwo.Finance.Weeks.dll`, ponieważ typ nie ma kodu źródłowego w repozytorium i nie jest
osiągalny przez "go to definition").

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

Źródło reguły: OpenWiki, strona `openwiki/week-policy.md`, sekcja „Finance week” (bez zmian
względem oryginalnego planu).

## Poprawka: rzeczywiste API `FinanceWeek`

Oryginalny plan (`.plans/REZ-101.md`) zakładał, że `FinanceWeek.LocalDay(now, zone)` "zwraca
chwilę w UTC typu `DateTime`" i że granice tygodnia trzeba wyznaczyć ręcznie od tej chwili. To jest
niezgodne z rzeczywistą sygnaturą typu. Zweryfikowano przez LSP (hover na użyciach w
`RoomsController.Availability`) oraz przez reflection na `api/lib/Rezerwo.Finance.Weeks.dll`
(brak źródła do zwykłego "go to definition" — typ pochodzi z binarnej referencji, nie z projektu
w solucji), a następnie empirycznie, wywołując metody z przykładowymi datami dla Warszawy i Lizbony.

Rzeczywisty publiczny interfejs `Rezerwo.Finance.Weeks.FinanceWeek`:

```csharp
DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)
DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)
(DateTime start, DateTime endExclusive) Bounds(DateOnly date, TimeZoneInfo zone)
```

Zweryfikowane zachowanie (próbka na 2025-01-15 12:00 czasu Warszawy, środa, i na
2025-01-13 07:00 czasu Warszawy, poniedziałek):

- `LocalDay(instant, zone)` zwraca zwykłą kalendarzową `DateOnly` instantu w danej strefie
  (np. środowy instant → `2025-01-15`, DayOfWeek=Wednesday). To **nie** jest chwila UTC i **nie**
  jest świadome reguły tygodnia ani przesunięcia 06:00 — to zwykła konwersja instant → data lokalna.
- `Bounds(date, zone)` dla dowolnej daty z danego tygodnia (środa 15.01 lub poniedziałek 13.01)
  zwraca **te same** granice: `start = 2025-01-13T06:00:00`, `endExclusive = 2025-01-20T06:00:00`
  (rozpiętość dokładnie 7 dni). To jest dokładnie reguła tygodnia finansowego z sekcji wyżej —
  `Bounds` sam odnajduje poniedziałek 06:00 i następny poniedziałek 06:00, w lokalnym czasie danej
  strefy.
  **Uwaga, pierwsza wersja tej weryfikacji była błędna**: te wartości **nie** są gotowym UTC, mimo
  że tak wyglądają na pierwszy rzut oka. Sprawdziłem jawnie `DateTime.Kind` zwróconych pól — wynosi
  `Unspecified`, a wywołanie dla Warszawy, Lizbony i samego UTC jako `zone` daje identyczne „06:00:00”
  dla tej samej daty. To jest czas **lokalny** (wall-clock) danej strefy, nie UTC. Potwierdzenie
  krzyżowe: prawdziwa chwila UTC odpowiadająca poniedziałkowi 06:00 czasu Warszawy (zima, UTC+1) to
  `2025-01-13T05:00:00Z`, a nie `06:00:00Z` zwrócone przez `Bounds`. Użycie wyniku `Bounds`
  bezpośrednio jako granic UTC do porównania z `starts_at_utc` dałoby błędne wyniki dla stref innych
  niż UTC (przesunięcie o offset strefy).
- `FollowingMidnightUtc(day, zone)` to osobna, niepowiązana z tygodniem funkcja: zwraca północ
  (00:00 lokalnie) następnego dnia kalendarzowego po `day`, jako `DateTimeOffset` w UTC. To metoda,
  której już używa `RoomsController.Availability` do wyznaczenia końca dnia dostępności — nie
  dotyczy tygodnia i nie powinna być używana do liczenia `weekly_booking_count`.

Wniosek: do granic tygodnia wystarczą dwa wywołania — `LocalDay`, żeby ustalić "dzisiaj" w strefie
biura, i `Bounds` na tej dacie, żeby dostać gotową parę granic tygodnia `(start, endExclusive)`. Nie
trzeba ręcznie liczyć poniedziałku ani dodawać 7 dni, i `FollowingMidnightUtc` nie jest tu potrzebne.
Trzeba natomiast samodzielnie przeliczyć wynik `Bounds` z czasu lokalnego na UTC, dokładnie tak jak
już robi to `RoomsController.Availability` dla granic dnia (`RoomsController.cs:57-60`):
`new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime()`.

## Kroki implementacji (poprawione)

1. Wstrzyknij `TimeProvider` do `RoomsController` (konstruktor rekordowy, analogicznie do `Db db`).
2. Pobierz bieżący czas: `var now = timeProvider.GetUtcNow();` (zwraca `DateTimeOffset`, zgodnie
   z sygnaturą `LocalDay`/`Bounds`).
3. Rozszerz zapytanie SQL w `List`, aby dociągnąć strefę czasową biura: dodaj `JOIN offices o ON
   o.id=r.office_id` i kolumnę `o.time_zone`, wzorem `Availability` (który już robi
   `JOIN offices o ON o.id=r.office_id`). Rozszerz projekcję `RoomRow` o `string time_zone`.
4. Dla każdej unikalnej strefy czasowej (lub per wiersz, bo to tylko `TimeZoneInfo.FindSystemTimeZoneById`
   + dwa wywołania statyczne — tanie, nie wymaga cache'owania na tym etapie) wylicz:
   ```csharp
   var zone = TimeZoneInfo.FindSystemTimeZoneById(row.time_zone);
   var today = FinanceWeek.LocalDay(now, zone);
   var (localStart, localEnd) = FinanceWeek.Bounds(today, zone);
   var weekStart = new DateTimeOffset(localStart, zone.GetUtcOffset(localStart)).UtcDateTime;
   var weekEndExclusive = new DateTimeOffset(localEnd, zone.GetUtcOffset(localEnd)).UtcDateTime;
   ```
   `Bounds` zwraca czas **lokalny** danej strefy (`DateTimeKind.Unspecified`), nie UTC — trzeba go
   przeliczyć, analogicznie do `Availability` (`RoomsController.cs:57-60`). To jest poprawka
   względem oryginalnego planu, który mylnie zakładał użycie granic "bez dodatkowego przeliczania
   strefy".
5. Zlicz potwierdzone rezerwacje dla każdej sali: `status='confirmed' AND starts_at_utc >= @weekStart
   AND starts_at_utc < @weekEndExclusive AND room_id=@roomId` (start włącznie, koniec wyłącznie —
   zgodnie z regułą tygodnia). Najprościej jednym zapytaniem grupującym po `room_id` z zakresem
   obejmującym wszystkie potrzebne granice (różne biura mogą mieć różne granice tygodnia, więc
   zapytanie musi liczyć per biuro/strefa, nie jedną wspólną parą granic dla wszystkich sal).
6. Zachowaj aktywne sale bez pasujących rezerwacji — licz przez `LEFT JOIN`/`GROUP BY` albo
   doliczając w pamięci po stronie C#, tak by brak dopasowań dawał zero, a nie pominięcie sali.
7. Zmapuj wynik na istniejący rekord `Room` w `RoomsController.List`, dodając `weekly_booking_count`
   jako ostatni parametr pozycyjny rekordu.

## Zmiany w `RoomModels.cs`

Dodaj `weekly_booking_count` (int) do rekordu `Room`. Zweryfikowano przez wyszukanie wszystkich
użyć typu `Room` w `api/src` — jedynym miejscem, które go konstruuje lub zwraca, jest
`RoomsController.List` (żaden kontroler administracyjny ani endpoint dostępności nie zwraca `Room`),
więc rozszerzenie rekordu nie wycieka nowego pola do innych tras. To potwierdza (a nie tylko
zakłada, jak w oryginalnym planie) wymóg "Tylko `GET /rooms` zwraca nowe pole".

Nie zmieniaj `RoomRequest` ani `Office` — używane przez inne trasy administracyjne.

## Kryteria akceptacji

Bez zmian względem oryginalnego planu — potwierdzone jako wykonalne z rzeczywistym API:

- Użyj `ApiFactory.Clock` i odizolowanych danych w SQLite.
- Ustaw zegar przez `Clock.AdjustTime` na chwilę wcześniejszą niż domyślna data w fabryce.
- Sprawdź odpowiedź HTTP jako JSON, bez użycia nowego typu odpowiedzi C#.
- Sprawdź Warszawę i Lizbonę w chwili przypadającej między granicami ich tygodni.
- Dodaj rezerwacje na obu granicach tygodnia: dokładnie o 06:00 czasu lokalnego w poniedziałek
  (początek) i dokładnie o 06:00 czasu lokalnego w następny poniedziałek (koniec), w strefie
  czasowej biura.
- Rezerwacja potwierdzona na początku tygodnia jest uwzględniona, a na końcu nie.
- Rezerwacja, która tylko nachodzi na tydzień, bo zaczęła się przed nim, jest wyłączona z licznika.
- Rezerwacja anulowana nie jest uwzględniona. Sala bez pasujących rezerwacji nadal pojawia się na
  liście z licznikiem zero.
- Stały zegar daje osobne granice tygodnia dla Warszawy i Lizbony.
- Nadal działają filtry `officeId` i `equipment`, drugi bez rozróżniania wielkości liter.
- Tylko `GET /rooms` zwraca nowe pole.
- Sprawdź dokładne identyfikatory sal i ich liczniki.

## Testy

`api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy plik, jak w oryginalnym planie) —
dodatkowo warto jawnie przetestować `Bounds`/`LocalDay` pośrednio przez HTTP (bez nowego typu
odpowiedzi C#, zgodnie z kryteriami akceptacji), nie przez testy jednostkowe samego
`FinanceWeek` (to typ zewnętrzny, bez testowalnego źródła w tym repozytorium).

## Metodologia weryfikacji (do wiadomości recenzenta)

- LSP (wbudowany, bez Dockera): `hover` na wywołaniach `FinanceWeek.LocalDay` i
  `FinanceWeek.FollowingMidnightUtc` w `RoomsController.Availability` ujawnił sygnatury
  (`goToDefinition` zawiódł, bo typ pochodzi z referencji binarnej `api/lib/Rezerwo.Finance.Weeks.dll`
  bez dołączonych źródeł — oczekiwane dla tego typu referencji).
- Reflection (`dotnet run` na tymczasowym programie w katalogu scratch) na tej samej binarce ujawnił
  pełną listę metod publicznych, w tym pominiętą w oryginalnym planie metodę `Bounds`, oraz pozwolił
  empirycznie zweryfikować ich zachowanie dla Warszawy i Lizbony.
- Pierwszy szkic tego pliku powstał bez czytania `.plans/REZ-101-without-lsp.md`, zgodnie z
  poleceniem. Przed commitem wykryto rozbieżność między tym plikiem a wcześniej istniejącym
  `.plans/REZ-101-without-lsp.md` co do tego, czy `Bounds` zwraca już UTC — rozstrzygnięto ją
  przez dodatkową, niezależną weryfikację (`DateTime.Kind` zwróconych pól), nie przez przyjęcie
  tamtej treści na wiarę. Obie wersje po poprawce są zgodne co do konieczności przeliczenia
  strefy.
