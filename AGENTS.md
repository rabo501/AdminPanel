# AGENTS.md — AdminPanel

## Cel projektu

AdminPanel to aplikacja administracyjna Windows w technologii C# / WPF, wykorzystująca PowerShell, Active Directory, WinRM i SQLite. Aplikacja służy do bieżącego zarządzania domeną, stacjami roboczymi i serwerami oraz do diagnostyki infrastruktury.

Repozytorium: `rabo501/AdminPanel`

## Zasady pracy z repozytorium

1. **Domyślna gałąź robocza dla bieżących zadań: `Gamma`.**
2. Przed rozpoczęciem pracy sprawdź aktywną gałąź, stan katalogu roboczego i aktualny commit.
3. Nie przełączaj się na inną gałąź i nie twórz nowych gałęzi, chyba że użytkownik wyraźnie o to poprosi.
4. Nie wykonuj zmian na `Beta` ani innych gałęziach podczas pracy nad zadaniem dla `Gamma`.
5. Nie nadpisuj niezapisanych zmian użytkownika. Najpierw sprawdź `git status` i zachowaj istniejące modyfikacje.
6. Wprowadzaj małe, logiczne i możliwe do zweryfikowania zmiany.
7. Nie deklaruj, że aplikacja działa poprawnie, jeżeli nie została zbudowana i przetestowana. Wyraźnie odróżniaj testy wykonane od tych, których nie można było wykonać.
8. Nie twórz fikcyjnych wyników testów, logów, commitów ani informacji o stanie repozytorium.

## Kontekst środowiska

- Domena Active Directory: `bolkow.local`.
- Środowisko obejmuje około 50 komputerów domenowych.
- Stacje robocze: głównie Windows 11 Pro.
- Komunikacja zdalna: WinRM / PowerShell Remoting.
- Aktualizacje klientów są pobierane bezpośrednio z Windows Update; środowisko nie korzysta z WSUS.
- Na stacjach i serwerach może działać ESET Endpoint Security, w tym jego zapora.
- Aplikacja jest uruchamiana z uprawnieniami administratora domeny lub odpowiednio uprawnionego konta administracyjnego.
- Środowisko deweloperskie użytkownika: Visual Studio 2026; typowa ścieżka rozwiązania: `D:\Microsoft Visual Studio\2026\AdminPanel`.

Nie zakładaj, że wszystkie komputery są dostępne, mają identyczną konfigurację, wymagane moduły RSAT lub jednakowe wersje PowerShell.

## Zasady architektury

- Zachowuj istniejący podział odpowiedzialności pomiędzy View, ViewModel, Service, Core i skryptami PowerShell.
- WPF stosuje wzorzec MVVM. Logika biznesowa i operacje administracyjne nie powinny być umieszczane w code-behind widoków, jeśli pasują do istniejących usług lub ViewModeli.
- Korzystaj z istniejącego kontenera Dependency Injection i rejestracji usług. Nie twórz ręcznie dodatkowych instancji usług, jeżeli aplikacja już udostępnia je przez DI.
- Przed dodaniem nowej abstrakcji sprawdź, czy podobny mechanizm już istnieje.
- Zachowuj kompatybilność istniejących modeli, usług, ViewModeli i widoków.
- Unikaj dużych refaktoryzacji niezwiązanych bezpośrednio z zadaniem.
- Nie dodawaj nowych pakietów NuGet bez uzasadnienia i sprawdzenia zgodności z docelowym frameworkiem.

## WPF, MVVM i nawigacja

- Sprawdzaj `DataContext`, bindingi, `DataTemplate`, rejestrację ViewModeli i komend jako jeden przepływ.
- Dla komend weryfikuj zarówno `Execute`, jak i `CanExecute`.
- Każdy stan zajętości (`IsBusy`, `IsScanning`, `IsLoading` itp.) musi być przywracany w bloku `finally`, także po wyjątku i anulowaniu.
- Nie pozostawiaj komend trwale zablokowanych po nieudanej operacji.
- Przełączanie widoków nie może zależeć od zakończenia długiego skanowania, o ile nie ma ku temu uzasadnionego wymogu.
- Ponowne otwarcie widoku musi być bezpieczne. Sprawdź, czy nie uruchamia niepotrzebnie kolejnych skanów ani nie tworzy duplikatów subskrypcji i zadań.
- Nie nadpisuj `DataContext` w widoku, jeśli jest dostarczany przez mechanizm MVVM lub `DataTemplate`.
- Błędy bindingów i wyjątków UI powinny być diagnozowalne; nie ukrywaj ich pustymi blokami `catch`.

## Asynchroniczność i zadania w tle

- Nie wykonuj operacji sieciowych, AD, WinRM, PowerShell, dyskowych ani długotrwałych zapytań SQLite na wątku UI.
- Stosuj `async` / `await` i poprawne przekazywanie `CancellationToken`.
- Unikaj `.Wait()`, `.Result` i `GetAwaiter().GetResult()` w ścieżkach UI.
- Ustalaj rozsądne timeouty dla operacji zdalnych. Niedostępny host nie może blokować całego skanowania.
- Zadbaj o poprawne zwalnianie procesów, strumieni, uchwytów, sesji PowerShell i innych zasobów (`using`, `await using`, `Dispose`).
- Wyjątki, anulowanie i timeout muszą prowadzić do spójnego zakończenia zadania oraz przywrócenia stanu interfejsu.
- Operacje długotrwałe powinny być widoczne w istniejącym mechanizmie zadań w tle. Jeśli go używasz, rejestruj rozpoczęcie, postęp/status, zakończenie, anulowanie i błąd.
- Nie dodawaj równoległego, drugiego rejestru zadań bez sprawdzenia istniejącego rozwiązania.
- Nie uruchamiaj automatycznie ciężkich skanów przy każdym wejściu do widoku. Preferuj cache i jawne odświeżanie przez użytkownika.
- Jeśli automatyczne zadanie jest konieczne, musi być lekkie, mieć określony cykl życia i być widoczne dla użytkownika.

## PowerShell i administracja zdalna

- Sprawdź istniejący sposób uruchamiania PowerShell i używaj wspólnej infrastruktury projektu.
- Parametry przekazuj bezpiecznie; unikaj składania poleceń z niezaufanych danych wejściowych.
- Skrypty muszą obsługiwać błędy per komputer i zwracać wynik, który można jednoznacznie sparsować.
- Utrzymuj rozdział danych wynikowych i komunikatów diagnostycznych. Nie dopisuj przypadkowych komunikatów do strumienia JSON.
- Uwzględniaj niedostępność WinRM, brak uprawnień, timeout, brak modułów RSAT i różnice wersji systemu.
- Nie traktuj braku odpowiedzi jako potwierdzenia awarii konkretnej usługi.
- Nie zakładaj, że usługa Windows Update musi być stale uruchomiona.
- Nie zakładaj, że wykrycie produktu antywirusowego oznacza aktualne sygnatury lub prawidłowe działanie ochrony.
- Nie zmieniaj ustawień zapory, polityk domenowych, kont ani konfiguracji klientów bez wyraźnego zakresu zadania.
- Nie zapisuj haseł, tokenów ani innych sekretów w kodzie, logach, argumentach procesów lub repozytorium.

## Dane, SQLite i audyt

- Zachowuj istniejący sposób inicjalizacji i migracji bazy danych.
- Operacje na bazie wykonuj asynchronicznie, gdy wspierają to używane API i architektura.
- Unikaj blokowania UI podczas odczytu i zapisu.
- Obsługuj błędy blokad, uszkodzenia lub niedostępności bazy w sposób diagnostyczny.
- Nie usuwaj historii ani danych audytowych bez uzasadnienia i wyraźnego zakresu.
- Logi nie mogą zawierać haseł, sekretów ani niepotrzebnych danych wrażliwych.
- Zmiany schematu muszą być zgodne ze sposobem migracji i obsługą istniejących baz użytkowników.

## Interfejs i lokalizacja

- Interfejs użytkownika powinien być po polsku, czytelny i spójny.
- Zachowuj poprawne kodowanie UTF-8; nie wprowadzaj BOM/mojibake ani błędnego kodowania skryptów.
- Projektuj widoki z myślą o małych ekranach i sesjach RDP.
- Unikaj nakładających się kontrolek, obciętych przycisków i wymuszonych rozmiarów, które ograniczają skalowanie.
- Dla długich operacji pokazuj status i komunikat zrozumiały dla administratora.
- Nie pokazuj fałszywego postępu. Jeśli postęp nie jest znany, pokaż etap lub komunikat o wykonywanej czynności.
- Przed zmianą wyglądu sprawdź style, zasoby i konwencje używane w pozostałych widokach.

## Bezpieczeństwo i niezawodność

- Traktuj dane z AD, komputerów zdalnych, skryptów i plików jako dane wejściowe, które mogą być niekompletne lub niepoprawne.
- Waliduj dane przed wykonaniem operacji administracyjnych.
- Stosuj zasadę najmniejszych uprawnień, gdzie jest to możliwe.
- Nie osłabiaj zabezpieczeń ani nie wyłączaj kontroli certyfikatów, zapory czy mechanizmów bezpieczeństwa w celu obejścia błędu.
- Operacje zmieniające stan systemu powinny mieć czytelne potwierdzenie, wynik i wpis audytowy.
- Nie wykonuj destrukcyjnych operacji na komputerach domenowych w ramach testów bez wyraźnej zgody.

## Procedura realizacji zadania

Przed zmianami:

1. Odczytaj te instrukcje i instrukcje z niższych katalogów, jeśli istnieją.
2. Sprawdź gałąź, commit i `git status`.
3. Odszukaj istniejące implementacje powiązane z zadaniem.
4. Ustal rzeczywistą przyczynę problemu, zamiast wprowadzać poprawkę wyłącznie w warstwie UI.
5. Określ zakres plików i ryzyko zmiany.

Podczas pracy:

1. Wprowadzaj możliwie małe zmiany.
2. Zachowuj istniejące konwencje kodu.
3. Dodaj lub zaktualizuj testy, jeśli projekt ma odpowiednią infrastrukturę.
4. Nie usuwaj testów ani nie obchodź ich, aby uzyskać zielony wynik.
5. Aktualizuj dokumentację, jeśli zmiana wpływa na sposób używania, konfigurację lub wdrożenie.

Po zmianach:

1. Zbuduj rozwiązanie i uruchom dostępne testy.
2. Sprawdź `git diff` oraz `git status`.
3. Zweryfikuj, że nie zmieniono plików niezwiązanych z zadaniem.
4. Zapisz wynik kompilacji i testów.
5. W raporcie końcowym podaj commit bazowy i końcowy, zmienione pliki, wykonane testy oraz ograniczenia weryfikacji.
6. Nie twierdź, że testy domenowe lub zdalne zostały wykonane, jeśli nie było dostępu do odpowiedniego środowiska.

## Priorytety projektu

Przy podejmowaniu decyzji technicznych kieruj się kolejnością:

1. Stabilność i brak blokowania interfejsu.
2. Poprawność operacji administracyjnych i bezpieczeństwo.
3. Czytelna diagnostyka oraz wiarygodny status zadań.
4. Wydajność przy obsłudze około 50 komputerów.
5. Użyteczność interfejsu w RDP i na małych ekranach.
6. Łatwość utrzymania i ograniczenie zbędnej złożoności.

## Informacje o aplikacji

- Nazwa: AdminPanel
- Wersja aplikacji: 1.0 (o ile kod lub dokumentacja nie wskazują nowszej)
- Autor: Rafał Bonna
- Główne technologie: C#, WPF, PowerShell, Active Directory, WinRM, SQLite
