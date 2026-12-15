# Audyt i weryfikacja AdminPanel — Gamma

**Data audytu:** 2026-12-15  
**Gałąź:** `Gamma`  
**Commit początkowy:** `c7c25baa38b8f5420fa31bdac5fdda0f0650261a`

## Zakres i metoda

Przed analizą pobrano `origin/Gamma`. Lokalna gałąź `Gamma` była czysta i wskazywała ten sam commit co zdalna gałąź. Obejrzano rozwiązanie i projekty Core/WPF/Tests, rejestrację DI, nawigację, szablony DataTemplate, widoki XAML, ViewModele, kolejkę SQLite, runner PowerShell, skrypty kondycji domeny i inwentaryzacji oraz wybrane skrypty zdalne i obsługę pamięci pulpitu. Wyszukano blokujące wywołania, ścieżki uruchamiania PowerShell i obsługę zadań.

## Podsumowanie

Przyciski w dwóch zgłoszonych modułach były poprawnie powiązane. `MainViewModel.Navigate` przekazuje singletonowe ViewModele jako `CurrentView`, a `App.xaml` mapuje ich typy na właściwe widoki. Toolkit generował `RefreshCommand` poprawnie; w kodzie nie było warunku `CanExecute`, który stale blokowałby polecenia. W czasie działania `AsyncRelayCommand` automatycznie blokuje ponowne wykonanie tej samej komendy.

Rzeczywistym problemem operacyjnym było oczekiwanie na proces PowerShell bez limitu czasu ani przycisku anulowania. Skrypt kondycji wykonuje serię odpytań dla każdego kontrolera, a skan inwentaryzacji odpytuje komputery przez WinRM. Niedostępny lub wolno odpowiadający host mógł więc długo utrzymywać komendę w stanie wykonywania, przez co przycisk wyglądał na nieaktywny. Operacje tych modułów nie były rejestrowane w `TaskQueueService`, więc konsola zadań i licznik pulpitu nie pokazywały przyczyny oczekiwania.

## Potwierdzone problemy i poprawki

| Priorytet | Problem i dowód | Zmiana |
|---|---|---|
| **Wysoki — naprawiony** | `InfrastructureHealthViewModel.RefreshAsync` i `SoftwareInventoryViewModel.RefreshAsync` czekały na PowerShell/WinRM bez limitu i bez komendy anulowania. `PowerShellRunner.RunScriptFileAsync` kończy proces po anulowaniu tokenu, lecz oba widoki nie przekazywały tokenu. | Oba skany mają limit czasu (5 i 10 minut), przekazują token do runnera i mają osobną komendę anulowania. Runner po anulowaniu zabija proces PowerShell wraz z procesami potomnymi. Status jasno komunikuje anulowanie lub przekroczenie limitu. |
| **Wysoki — naprawiony** | Skany obu modułów bezpośrednio uruchamiały usługi i nie korzystały z `TaskQueueService`; brakowało ich w SQLite, konsoli zadań i liczniku pulpitu. | Oba skany są rejestrowane jako zadania centralne, raportują etap pracy i kończą stanem sukcesu, błędu lub anulowania. |
| **Średni — nierozwiązany, poza zgłoszonymi modułami** | `MainViewModel.Navigate` anuluje token używany do ochrony końcowego komunikatu statusu, ale nie przekazuje go do części już uruchomionych operacji `LoadIfNeededAsync` ani wywołań komend innych modułów. Nawigacja nie zatrzymuje więc automatycznie wszystkich wcześniejszych operacji. | Do rozważenia w osobnej zmianie obejmującej kontrakt anulowania tych modułów. Nie rozszerzono poprawki bez przeglądu wszystkich ich cykli życia. |

## Pozostałe ustalenia

### Architektura i nawigacja

- ViewModele i usługi są rejestrowane jako singletony w `App.xaml.cs`; wielokrotna nawigacja do kondycji/inwentaryzacji nie tworzy nowych instancji tych obiektów.
- `ContentControl` korzysta z typowanych `DataTemplate` z `App.xaml`. Nie znaleziono nadpisania `DataContext` w dwóch analizowanych widokach.
- Rozdział View/ViewModel/Service jest zasadniczo zachowany; usługi PowerShell są w Core, a widoki prezentują stan ViewModeli.
- Część innych modułów inicjuje pobieranie przy pierwszym wejściu (np. Monitoring, GPO, zgodność aktualizacji, środowisko). Są to wywołania warunkowe lub jednorazowe dzięki singletonom i lokalnemu stanowi. Należy jednak pamiętać, że powrót do modułu nie anuluje automatycznie wszystkich rozpoczętych wcześniej operacji.

### Operacje asynchroniczne i PowerShell

- W przeszukanych ścieżkach C#/WPF nie znaleziono `.Wait()`, `.Result` ani `GetAwaiter().GetResult()`.
- Standardowy runner uruchamia PowerShell jako osobny proces, asynchronicznie czyta stdout/stderr, przekazuje argumenty przez `ArgumentList`, a przy anulowaniu zabija drzewo procesu. Zwalnia proces i kopię skryptu w `finally`.
- `Get-SoftwareInventoryBatch.ps1` korzysta z `Invoke-Command` z limitem równoległości; błędy remotingowe zbiera, a hosty bez odpowiedzi ujmuje na liście nieudanych. Skrypt zwraca JSON z liczbą odpowiedzi i błędami połączeń.
- `Get-DomainControllersHealth.ps1` izoluje błędy wielu poszczególnych kontroli i zwraca wyniki JSON; brak modułu AD kończy operację błędem. Kontrole usług, NTP i WinRM dla kontrolerów wykonywane są sekwencyjnie, co przy większej liczbie DC może wydłużyć skan — teraz ogranicza je maksymalny czas procesu.
- Nie wszystkie długotrwałe operacje całej aplikacji mają wspólny limit czasu. To pozostaje ryzykiem poza dwoma naprawionymi skanami.

### Konsola zadań i wydajność

- Centralna kolejka trwale zapisuje status, postęp i komunikat, emituje zdarzenia do pulpitu oraz oznacza niedokończone zadania jako przerwane przy starcie aplikacji.
- Kolejka uruchamia jedno zadanie nadrzędne naraz. Równoległość zdalna jest realizowana wewnątrz skryptów/usług. Dlatego kilka operacji zarejestrowanych równocześnie może oczekiwać w kolejce; licznik pulpitu zgodnie z README pokazuje zadania „W trakcie”, nie pozycje oczekujące.
- Postęp inwentaryzacji jest etapowy, a nie liczony per komputer, bo skrypt wsadowy nie raportuje wiarygodnych zdarzeń per host.
- Po dodaniu rejestracji, błędy i anulowanie skanów przechodzą przez istniejący mechanizm zakończenia kolejki, który usuwa wpis z aktywnych zadań.

### Stabilność, bezpieczeństwo i UI

- Argumenty uruchomienia skryptów są przekazywane jako osobne argumenty procesu; nazwy komputerów są walidowane przed utworzeniem listy wejściowej do skryptu.
- Operacje AD, SQLite i aktualizacji mają osobne usługi oraz audyt. Szeroki zakres istniejących skryptów zdalnych nie został przetestowany na prawdziwych hostach.
- Widoki kondycji i inwentaryzacji używają wirtualizacji w `DataGrid`; okno ma minimalny rozmiar i przewijany panel nawigacyjny. Pełny test DPI/RDP i małych ekranów wymaga uruchomienia WPF na Windows.
- Nie wykonano pełnego dynamicznego sprawdzenia bindingów. Kompilacja WPF przeszła, a powiązania dwóch akcji i mapowania widoków sprawdzono statycznie.

## Zmodyfikowane pliki

- `src/AdminPanel.Wpf/ViewModels/InfrastructureHealthViewModel.cs` — rejestracja zadania, limit, anulowanie i status.
- `src/AdminPanel.Wpf/ViewModels/SoftwareInventoryViewModel.cs` — rejestracja zadania, limit, anulowanie i status.
- `src/AdminPanel.Wpf/ViewModels/MainViewModel.cs` — wybór komendy anulowania wraz z bieżącą akcją widoku.
- `src/AdminPanel.Wpf/MainWindow.xaml` — przycisk anulowania przy akcji modułu.
- `docs/AUDIT_GAMMA.md` — niniejszy raport.

## Weryfikacja

- `dotnet build AdminPanel.slnx -c Release` — powodzenie, 0 ostrzeżeń, 0 błędów; zbudowano Core, Tests i WPF.
- `dotnet test AdminPanel.slnx -c Release --no-build` — powodzenie, 27/27 testów.
- Nie wykonano testów z rzeczywistą domeną, kontrolerami domeny ani komputerami WinRM. Nie potwierdzono zatem czasu odpowiedzi środowiska docelowego, dostępności RSAT, uprawnień, scenariusza niedostępnego hosta ani zachowania skryptów na konkretnych konfiguracjach.
- Nie uruchomiono interfejsu WPF w tej sesji; ponowne otwieranie widoków, stan kontrolek i RDP nie zostały sprawdzone interaktywnie.

## Zalecenia

1. Przetestować ręcznie oba skany na małej grupie hostów, w tym z jednym hostem wyłączonym; zweryfikować anulowanie, wpisy w konsoli i powrót do innych modułów.
2. Rozważyć przekazywanie tokenów nawigacji do `LoadIfNeededAsync` i innych automatycznych odczytów, aby przejście dalej zatrzymywało niepotrzebną pracę.
3. Rozszerzać limity czasu i anulowanie na pozostałe kosztowne operacje stopniowo, według zachowania danego skryptu i wymagań zdalnego zadania.
4. Jeśli potrzebny jest podgląd kolejki, pokazywać osobno liczbę pozycji oczekujących i aktywnych; obecny licznik pulpitu celowo liczy tylko zadania rozpoczęte.

**Commit końcowy:** commit zapisujący ten raport i poprawki na `Gamma` (identyfikator podano w podsumowaniu wykonania; źródłem prawdy jest `HEAD` gałęzi).
