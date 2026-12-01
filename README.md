# AdminPanel – Dokumentacja funkcjonalności projektu (gałąź `Alpha`)

**AdminPanel** to aplikacja desktopowa dla systemu Windows (`.NET 10`, `WPF`, `C#`, `CommunityToolkit.Mvvm`, `SQLite`, `Windows PowerShell 5.1`), przeznaczona do codziennej administracji infrastrukturą Active Directory, stacjami roboczymi oraz serwerami w środowisku domenowym.

Wszystkie operacje zdalne i domenowe wykonywane są w kontekście aktualnie zalogowanego konta Windows administratora, z wykorzystaniem kontrolowanych skryptów PowerShell 5.1 (kodowanych w `UTF-8 BOM`) oraz pełnym rejestrowaniem działań w lokalnym dzienniku audytu (`SQLite`).

---

## 1. Architektura i warstwy systemu

- **Warstwa prezentacji (`Views/`, `MainWindow.xaml`)**: interfejs WPF oparty o architekturę MVVM, z bocznym panelem nawigacyjnym podzielonym na **Obszar roboczy** i **Narzędzia**.
- **Warstwa logiki widoku (`ViewModels/`)**: obiekty `ObservableObject` i komendy `RelayCommand` (`CommunityToolkit.Mvvm`), obsługujące filtrowanie (`ICollectionView`), asynchroniczne zadania w kolejce oraz raportowanie postępu.
- **Warstwa usług (`Services/`)**:
  - `PowerShellRunner` – bezpieczne uruchamianie zatwierdzonych skryptów `.ps1` oraz interaktywnej konsoli PowerShell 5.1.
  - `TaskQueueService` – centralna kolejka zadań z limitem równoległości (`SemaphoreSlim`), postępem procentowym i możliwością anulowania zadań oczekujących.
  - `DatabaseInitializer` & lokalna baza `AdminPanel.db` (`Microsoft.Data.Sqlite.Core`) – 9 tabel przechowujących historię audytu, okna serwisowe, snapshot pulpitu, konfigurację, kolejkę zadań, harmonogram uruchomień, pamięć podręczną hostów (`HostInventoryCache`), bibliotekę skryptów (`PowerShellSnippets`) oraz szablony użytkowników (`UserTemplates`).
- **Warstwa skryptów (`Scripts/*.ps1`)**: 17 skryptów Windows PowerShell 5.1 (wszystkie z `UTF-8 BOM`), komunikujących się przez moduł `ActiveDirectory`, `CIM/WinRM`, `WUA` (Windows Update Agent) oraz polecenia systemowe Windows.

---

## 2. Moduły obszaru roboczego

### 2.1. Pulpit główny (`DashboardView`)
- **Karty KPI środowiska**:
  - Liczba wszystkich i aktywnych kont komputerów w AD.
  - Dostępność hostów przez CIM/WinRM (online / niedostępne).
  - Liczba serwerów online względem wszystkich serwerów w AD.
  - Komputery wymagające aktualizacji oraz łączna liczba dostępnych aktualizacji.
  - Komputery oczekujące na restart (`RebootPending`) – restart nie jest wykonywany automatycznie.
  - **Alerty wygasania** – łączna liczba kont AD wygasających w ciągu 14 dni (lub wygasłych w ostatnich 30 dniach) oraz certyfikatów serwerowych zbliżających się do daty wygaśnięcia.
- **Tabele operacyjne**:
  - Lista komputerów oczekujących na restart (z wersją systemu i czasem ostatniego rozruchu).
  - Najbliższe zaplanowane okna serwisowe.
  - **Alerty wygasania kont AD i certyfikatów serwerowych** (kategoria, obiekt/serwer, szczegóły, pozostało dni, data wygaśnięcia).
  - Ostatnie 10 operacji z dziennika audytu.
- **Pamięć podręczna i eksport**: przy starcie prezentuje ostatni zapisany snapshot z SQLite (bez automatycznego skanowania sieci); umożliwia ręczne odświeżenie całości oraz **eksport raportu infrastruktury do pliku CSV**.

---

### 2.2. Active Directory – komputery (`AdComputersView`)
- **Przegląd i filtrowanie**:
  - Wyszukiwanie po nazwie, nazwie DNS, systemie operacyjnym lub DN.
  - Filtr kategorii: *Wszystkie*, *Stacje robocze*, *Serwery*, *Nieaktywne* (wg progu dni z konfiguracji), *Wyłączone*.
  - Liczniki KPI: Wszystkie, Włączone, Wyłączone, Serwery, Nieaktywne.
  - Automatyczne rozpoznawanie roli (`Serwer` / `Stacja robocza`) i wyodrębnianie OU.
- **Zarządzanie obiektem AD (`Set-ADComputerManagement.ps1`)**:
  - Włączanie i wyłączanie konta komputera w AD.
  - Przenoszenie komputera do wybranego lub wpisanego OU (z podpowiedzią znanych jednostek OU).
  - Trwałe usuwanie obiektu komputera z AD (z podwójnym potwierdzeniem).
- **Odzyskiwanie – BitLocker i LAPS**:
  - Audytowany odczyt kluczy odzyskiwania BitLocker (`msFVE-RecoveryInformation`) oraz hasła administratora lokalnego LAPS (`ms-Mcs-AdmPwd` / Windows LAPS `msLAPS-Password` + data wygaśnięcia).

---

### 2.3. Użytkownicy i Grupy AD (`AdUsersView`, `AdGroupExplorerWindow`, `CsvUserImportDialog`, `OffboardingDialog`)
- **Przegląd i szybkie filtry**:
  - Wyszukiwarka pełnotekstowa (nazwa, login SAM, UPN, e-mail, dział, stanowisko, firma, biuro, telefon, OU).
  - Szybkie filtry: *Wszyscy*, *Zablokowani*, *Wyłączeni*, *Hasło wygasłe*, *Hasło bezterminowe*, *Nieaktywni*.
  - Liczniki KPI: Wszystkie, Aktywne, Wyłączone, Zablokowane.
- **Operacje pojedyncze i zbiorcze**:
  - Zbiorcze włączanie, wyłączanie i odblokowywanie zaznaczonych kont (`Ctrl`/`Shift`).
  - Bezpieczny reset hasła (`SecureString`, bez przechowywania hasła w pamięci jawnej).
  - Edycja atrybutów AD (`Set-ADUserProperties.ps1`): nazwa wyświetlana, e-mail, dział, stanowisko, opis, biuro, telefon, firma.
  - Zarządzanie członkostwem w grupach (wyszukiwanie grup w AD, dodawanie i usuwanie użytkownika).
  - Polityka hasła i ważności konta: wymuszenie zmiany hasła przy logowaniu, hasło bezterminowe / wygasające, ustawienie i czyszczenie daty wygaśnięcia konta, przeniesienie do OU.
  - **Gdzie zalogowany?**: wyszukuje ostatnio aktywne sesje użytkownika na stacjach roboczych i sesjach RDP serwerów na podstawie cache `HostInventoryCache`.
- **Onboarding i szablony**:
  - Tworzenie nowego (domyślnie wyłączonego) konta AD (`New-ADUser.ps1`) z opcjonalnym kopiowaniem grup z konta wzorcowego.
  - **Szablony onboardingu (`UserTemplates`)**: zapisywanie profilu wybranego użytkownika (dział, stanowisko, biuro, firma, OU, grupy) w SQLite i ponowne użycie w formularzu tworzenia konta.
  - **Masowy import z CSV (`CsvUserImportDialog`)**: wczytywanie listy użytkowników z `.csv`, generowanie przykładowego pliku CSV, walidacja składni loginów oraz wykrywanie kolizji SAM/UPN z istniejącymi kontami w AD przed utworzeniem kont.
- **Kreator offboardingu (`OffboardingDialog` + `Invoke-ADUserOffboarding.ps1`)**:
  - Jednoetapowa procedura odejścia pracownika z konfigurowalnymi krokami: wyłączenie konta, ustawienie losowego złożonego hasła, usunięcie ze wszystkich grup zabezpieczeń (z raportem usuniętych grup w audycie), ukrycie w GAL Exchange (`msExchHideFromAddressLists`), wpisanie notatki audytowej w opisie oraz przeniesienie do OU dla wyłączonych kont.
- **Eksplorator grup AD (`AdGroupExplorerWindow` + `Get-ADGroupMembers.ps1`)**:
  - Szybki dostęp do grup uprzywilejowanych (*Domain Admins*, *Enterprise Admins*, *Administrators*, *Schema Admins*, *Account Operators*) oraz wyszukiwanie dowolnej grupy AD.
  - Odczyt członków bezpośrednich lub rekurencyjnych (rozwijanie grup zagnieżdżonych) ze statusem konta i adresem e-mail.
  - Eksport składu wybranej grupy do pliku CSV.
- **Eksport użytkowników**: pełny eksport przefiltrowanej listy użytkowników AD do pliku CSV z logowaniem w audycie.

---

### 2.4. Stacje robocze (`WorkstationsView`)
- **Inwentaryzacja CIM/WinRM (`Get-WorkstationInventory.ps1`)**:
  - Równoległe skanowanie wybranych stacji z paskiem postępu i zapisem wyników w lokalnej pamięci podręcznej SQLite (`HostInventoryCache`).
  - Odczyt: status dostępności, aktualnie zalogowany użytkownik interaktywny i stan sesji, adresy IP, adresy MAC, rola domenowa, producent/model, RAM całkowity i wolny, wersja i kompilacja Windows, procesor, uptime, ostatni rozruch, flaga oczekującego restartu oraz podsumowanie dysków.
  - Filtrowanie po nazwie, DNS, systemie, użytkowniku lub IP oraz przełącznik uwzględniania serwerów.
- **Szybkie akcje zdalne i wsparcie Helpdesk L1/L2 (`Invoke-WorkstationAction.ps1`)**:
  - Test łączności: `Ping` oraz sprawdzenie portów TCP `5985` (WinRM), `3389` (RDP) i `445` (SMB).
  - **RDP (`mstsc.exe`)** oraz **Pomoc zdalna (`msra.exe /offerra`)** do współdzielenia sesji użytkownika.
  - **Wake-on-LAN**: wysyłanie pakietu Magic Packet (UDP port 9) z wykorzystaniem zapisanych adresów MAC z cache.
  - **Wysyłanie komunikatów** na ekran zalogowanych użytkowników (`msg.exe`).
  - **Akcje naprawcze**: `gpupdate /force`, restart bufora wydruku z czyszczeniem kolejki (`Spooler`), czyszczenie pamięci podręcznej DNS (`ipconfig /flushdns` + `Clear-DnsClientCache`), czyszczenie `Windows\Temp` i `SoftwareDistribution\Download`.
  - **Zarządzanie sesją i zasilaniem**: wylogowanie aktywnych sesji (`quser`/`logoff`), zaplanowany restart lub wyłączenie (60 s) z potwierdzeniem.
  - **Zdalne wdrażanie i utrzymanie**: cicha instalacja pakietów `.msi` / `.exe` z udziału sieciowego lub przez `winget:ID` oraz usuwanie nieaktywnych, niezalogowanych profili użytkowników starszych niż N dni.
- **Zdalna diagnostyka stacji (`Get-WorkstationDiagnostics.ps1`)**:
  - **Procesy**: lista uruchomionych procesów (PID, RAM, CPU, linia poleceń) z możliwością zakończenia wybranego procesu.
  - **Usługi**: lista usług z możliwością uruchomienia, zatrzymania i restartu.
  - **Dziennik zdarzeń (48h)**: błędy i ostrzeżenia z dzienników `System` i `Application`.
  - **Oprogramowanie**: lista zainstalowanych aplikacji (z rejestru 64/32-bit).
  - **Udziały SMB** oraz **Test portów TCP**.
  - **Wynik GPO (`gpresult /r`)**: podgląd zastosowanych obiektów zasad grupy na wybranej stacji.

---

### 2.5. Serwery i Kontrolery Domeny (`ServersView`)
- **Kontrola zdrowia serwerów (`Get-ServerHealth.ps1`)**:
  - Skanowanie równoległe serwerów wyfiltrowanych wg roli lub zdefiniowanego `ServerOuFilter`, z zapisem w cache SQLite.
  - Metryki KPI: liczba serwerów, online, zatrzymane usługi automatyczne, alerty dyskowe, wygasające certyfikaty.
  - Szczegóły na zakładkach:
    - **Usługi automatyczne i systemowe**: filtr *tylko zatrzymane usługi Auto* + uruchamianie i restart wybranej usługi.
    - **Wolumeny i dyski**: pojemność, wolne GB/% oraz flaga alertu poniżej skonfigurowanego progu.
    - **Dziennik zdarzeń (48h)**: błędy krytyczne i błędy z dzienników `System` i `Application`.
    - **Otwarte pliki SMB**: lista aktywnie otwartych plików (`Get-SmbOpenFile`) z możliwością zdalnego zamknięcia zablokowanego uchwytu (`Close-SmbOpenFile`).
    - **Wygasające certyfikaty**: certyfikaty z magazynu `Cert:\LocalMachine\My` wygasające w skonfigurowanym oknie dni.
    - **Błędne zadania harmonogramu**: włączone zadania `ScheduledTask` zakończone kodem błędu.
    - **Aktywne sesje RDP** oraz liczba sesji SMB i zainstalowane role Windows (`Get-WindowsFeature`).
- **Kontrola kontrolerów domeny / replikacji AD (`Get-DomainControllersHealth.ps1`)**:
  - Zakładka **Kondycja DC / Replikacja AD**: lista kontrolerów domeny z lokacją (`Site`), IP, rolą Global Catalog, stanem replikacji AD (`Get-ADReplicationFailure`), odchyłką czasu NTP (`w32tm`) oraz stanem kluczowych usług (`NTDS`, `DNS`, `Netlogon`, `W32Time`, `DFSR`).
- **Bezpieczne operacje serwisowe Pre/Post-Check (`Invoke-ServerMaintenancePrePost.ps1`)**:
  - **Pre-Check usług**: zapisuje listę aktualnie uruchomionych usług automatycznych jako punkt bazowy.
  - **Bezpieczny restart**: automatycznie wykonuje Pre-Check, a następnie inicjuje restart serwera z opóźnieniem 60 s.
  - **Post-Check usług**: porównuje bieżący stan usług z zapisanym punktem bazowym i wskazuje ewentualne brakujące usługi.

---

### 2.6. Aktualizacje Windows (`WindowsUpdatesView`)
- **Skanowanie (`Get-WindowsUpdates.ps1`)**: zdalne odpytanie agenta WUA o dostępne aktualizacje (z domyślnym pominięciem sterowników i aktualizacji opcjonalnych), z prezentacją tytułu, numerów KB, ważności, rozmiaru i stanu pobrania.
- **Kontrolowana instalacja (`Install-WindowsUpdates.ps1`)**:
  - Selektywne zaznaczanie konkretnych aktualizacji do instalacji.
  - Kolejka równoległa z możliwością anulowania oczekujących komputerów (już rozpoczęte instalacje są bezpiecznie kończone).
  - **Integracja z Pre/Post-Check i restartem**: opcjonalne uruchomienie *Pre-Check* usług automatycznych przed instalacją, *Post-Check* po zakończeniu oraz opcjonalny kontrolowany restart (60 s) maszyn wymagających ponownego uruchomienia.
  - Automatyczny skan kontrolny po zakończeniu instalacji.

---

### 2.7. Okna serwisowe (`MaintenanceWindowsView`)
- Definiowanie planowanych okien serwisowych (nazwa, data i godzina rozpoczęcia, czas trwania 15–1440 min, powtarzanie: *Jednorazowo*, *Codziennie*, *Co tydzień*, zakres komputerów, uwagi).
- Obsługa harmonogramu w tle (`MaintenanceScheduleService`): automatyczne uruchamianie skanowania Windows Update w oknie czasowym (gdy aplikacja jest uruchomiona i zaznaczono *Auto-skan*), z zapisem uruchomień w tabeli `ScheduledWindowRuns`.

---

## 3. Moduły narzędziowe

### 3.1. Konsola własnych skryptów PowerShell (`PowerShellConsoleWindow`)
- Wbudowany edytor skryptów uruchamianych w `Windows PowerShell 5.1` ze strumieniowym podglądem wyjścia w czasie rzeczywistym, obsługą interaktywnego wejścia (`Read-Host`), limitem czasu (15 min), anulowaniem wykonania i kopiowaniem wyniku.
- **Biblioteka skryptów (`PowerShellSnippets`)**: wbudowane i własne skrypty zapisywane w SQLite (wczytywanie, zapisywanie, usuwanie własnych pozycji).
- **Kontekst zaznaczonych hostów**: przy otwieraniu konsoli z widoku *Stacje robocze* lub *Serwery* zaznaczone komputery są automatycznie wstrzykiwane jako zmienna `$Targets = @(...)`.
- Otwieranie i zapisywanie plików `.ps1` (z wymuszonym kodowaniem **UTF-8 BOM**).

### 3.2. Konsola zadań (`TaskQueueView`)
- Centralny podgląd kolejki bieżących i historycznych zadań administracyjnych (`TaskQueueItems`): typ operacji, nazwa, cel, postęp procentowy, status (*Oczekuje*, *W trakcie*, *Zakończono*, *Błąd*, *Anulowano*) i możliwość anulowania zadań oczekujących.

### 3.3. Historia i logi (`AuditLogView`)
- Trwały rejestr operacji wykonywanych przez administratora (`AuditEntries`) z czasem UTC, użytkownikiem Windows, nazwą operacji, celem, statusem i szczegółami.
- Wyszukiwanie tekstowe na żywo, filtrowanie po statusie (*Wszystkie*, *Sukces*, *Błąd*, *Ostrzeżenie*, *Zakończono*, *Informacja*) oraz **eksport przefiltrowanego audytu do CSV**.

### 3.4. Konfiguracja (`ApplicationSettingsView`)
- Przechowywanie ustawień w tabeli `ApplicationSettings` (nadpisującej wartości domyślne z `appsettings.json`):
  - **Active Directory**: preferowany kontroler domeny, `SearchBase`, filtr OU dla serwerów (`ServerOuFilter`), domyślne OU dla wyłączonych kont przy offboardingu (`DisabledUsersOu`).
  - **Alerty i limity**: limit równoległych zadań (`1–20`), próg ostrzegawczy wolnego miejsca na dyskach (`5–50%`), okno alertu wygasających certyfikatów (`7–180 dni`), próg nieaktywnych kont (`14–365 dni`).
  - **Narzędzia**: ścieżka klienta pulpitu zdalnego (`mstsc.exe`).

### 3.5. Stan środowiska (`EnvironmentCheckView`)
- Diagnostyka lokalnego stanowiska administratora (`EnvironmentCheckService`): weryfikacja dostępności `Windows PowerShell 5.1`, modułu `ActiveDirectory`, łączności z kontrolerem domeny / domeną, narzędzi systemowych oraz lokalnej bazy SQLite.

---

## 4. Struktura bazy danych (`AdminPanel.db`)

| Tabela | Przeznaczenie |
|---|---|
| `AuditEntries` | Rejestr audytu wszystkich operacji administracyjnych |
| `MaintenanceWindows` | Definicje okien serwisowych i ich harmonogramów |
| `ScheduledWindowRuns` | Historia automatycznych uruchomień w ramach okien serwisowych |
| `DashboardSnapshotCache` | Ostatni zapisany snapshot pulpitu głównego |
| `ApplicationSettings` | Konfiguracja domeny, progów alertowych i narzędzi |
| `TaskQueueItems` | Kolejka i historia zadań wykonywanych w tle |
| `HostInventoryCache` | Pamięć podręczna wyników skanowania stacji i serwerów (w tym adresy MAC i ostatni użytkownicy) |
| `PowerShellSnippets` | Biblioteka wbudowanych i własnych skryptów PowerShell |
| `UserTemplates` | Szablony onboardingu użytkowników AD |

---

## 5. Wymagania uruchomieniowe
- System **Windows 10 / 11** lub **Windows Server** w domenie Active Directory.
- Środowisko uruchomieniowe **.NET 10 Windows (`net10.0-windows`)**.
- **RSAT: Active Directory module for Windows PowerShell** na stacji administratora.
- Włączony **WinRM / PowerShell Remoting** oraz odpowiednie uprawnienia konta administratora na zarządzanych stacjach i serwerach.
