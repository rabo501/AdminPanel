# AdminPanel

**AdminPanel – Zarządzanie infrastrukturą IT**  
**Wersja:** 1.0  
**Autor:** Rafał Bonna  
**Platforma:** Windows / .NET 10 WPF

AdminPanel to aplikacja desktopowa wspomagająca administrację środowiskiem Windows i Active Directory. Udostępnia w jednym interfejsie narzędzia do zarządzania kontami i komputerami domenowymi, monitorowania infrastruktury, obsługi aktualizacji Windows, kontroli serwerów oraz rejestrowania działań administratora.

Aplikacja korzysta z bieżącej tożsamości Windows. Nie przechowuje haseł administratorów ani osobnego hasła do domeny. Zakres działania poszczególnych funkcji zależy od uprawnień użytkownika, konfiguracji domeny i dostępności usług zdalnego zarządzania.

> Dokumentacja opisuje funkcjonalności udostępnione w gałęzi **Gamma**. Przed wdrożeniem produkcyjnym należy przeprowadzić testy w docelowym środowisku.

## 1. Funkcjonalności

### Pulpit główny
Zbiorczy widok stanu środowiska i najważniejszych informacji administracyjnych. Wykorzystuje lokalną pamięć podręczną, aby przyspieszyć prezentację ostatnio zebranych danych. Nowy układ grupuje statystyki w kaflach i eksponuje niedostępne komputery, urządzenia oczekujące na restart, aktualizacje, alerty wygasania oraz ostatnie operacje. Pulpit pokazuje również licznik **zadań wykonywanych w tle**. Liczba jest aktualizowana na bieżąco na podstawie zdarzeń centralnej kolejki i obejmuje wyłącznie zadania ze statusem „W trakcie” – nie obejmuje pozycji oczekujących na uruchomienie. Przy wejściu na pulpit licznik jest odtwarzany z zapisanych danych kolejki.

### Active Directory – komputery
Przeglądanie i zarządzanie kontami komputerów domenowych, odczyt informacji o obiektach oraz wybranych danych związanych z kluczami odzyskiwania BitLocker. Operacje wymagają odpowiednich uprawnień w AD.

### Użytkownicy AD
Wyszukiwanie i przeglądanie kont, tworzenie użytkowników, korzystanie z szablonów, zmiana wybranych właściwości, operacje administracyjne oraz obsługa procesu offboardingu.

### Eksplorator grup
Wyszukiwanie grup i przeglądanie ich członków. Dostępne filtry obejmują wszystkie obiekty, konta wyłączone, zablokowane, nieaktywne, aktywne oraz obiekty inne niż użytkownicy.

Można zaznaczyć wiele kont i usunąć je z wybranej grupy. Operacja dotyczy członkostwa – **nie usuwa kont użytkowników z Active Directory**. Funkcja usuwa wyłącznie bezpośrednich członków będących kontami użytkowników. Obowiązuje limit 200 obiektów na operację i potwierdzenie administratora.

### Stacje robocze
Pobieranie listy komputerów z AD i zdalna inwentaryzacja. Zbierane dane obejmują m.in. system operacyjny, wersję i kompilację, producenta i model, procesor, pamięć, adresy IP i MAC, dyski, czas pracy oraz informację o oczekującym restarcie. Moduł zawiera także narzędzia wsparcia i zdalne akcje administracyjne.

### Monitoring infrastruktury
Odczyt obciążenia procesora, pamięci, wolnego miejsca na dyskach, stanu wybranych usług, oczekującego restartu, kanału zabezpieczeń domeny, zarejestrowanego produktu antywirusowego w Windows Security Center oraz liczby krytycznych zdarzeń systemowych z ostatnich 24 godzin. Pokazywany jest również stan usługi Windows Update (jej zatrzymanie nie jest samo w sobie traktowane jako błąd, ponieważ usługa może działać na żądanie). Progi ostrzegawcze są konfigurowalne. Skanowanie wielu komputerów wykorzystuje limit równoległości i pojedynczy proces PowerShell w trybie wsadowym. Po każdym skanowaniu migawki CPU, RAM, zdarzeń, dysków i alertów są zapisywane w lokalnej tabeli SQLite `MonitoringHistory`. Widok prezentuje ostatnie pomiary. Historia powstaje wyłącznie po ręcznie uruchomionym skanowaniu; aplikacja nie uruchamia w tle ciągłego monitoringu. Jest to skanowanie uruchamiane na żądanie, a nie ciągły agent monitorujący.

### Centrum kondycji infrastruktury
Osobny widok sprawdza kontrolery domeny: status replikacji AD, synchronizację czasu, DNS, WinRM, lokalizację AD, rolę Global Catalog oraz podstawowe usługi (NTDS, DNS, Netlogon, W32Time i DFSR). Jeżeli moduł RSAT DHCP jest dostępny, odczytuje również autoryzowane serwery DHCP. Kontrola jest uruchamiana ręcznie. Sprawdza także rozwiązywanie nazw DNS i dostępność WinRM do każdego kontrolera. Jeśli moduł RSAT DHCP jest dostępny na komputerze administratora, odczytuje autoryzowane serwery DHCP. Brak modułu DHCP lub odpowiedzi z hosta nie jest traktowany jako potwierdzona awaria usługi.

### Inwentaryzacja oprogramowania
Nowy moduł zbiera nazwy, wersje, wydawców i daty instalacji programów ze stacji roboczych domeny. Odczyt odbywa się wsadowo przez WinRM, z limitem równoległości zgodnym z konfiguracją aplikacji. Widok umożliwia filtrowanie po komputerze, nazwie programu, wersji i wydawcy oraz pokazuje liczbę komputerów, wpisów i unikalnych nazw programów. Dane pochodzą z rejestru Windows Uninstall (widoki 64-bit i WOW6432Node); aplikacje przenośne, pakiety użytkownika i część instalacji MSIX mogą nie być ujęte.

### Analizator zdarzeń Windows
Zdalny odczyt dzienników System i Application z wybranego komputera. Można wskazać zakres czasu (1–720 godzin) i limit wyników (10–1000). Wyniki obejmują zdarzenia krytyczne, błędy i ostrzeżenia, czas, identyfikator, źródło oraz opis. Dostępny jest filtr poziomu ważności. Moduł nie modyfikuje dzienników ani konfiguracji komputera. Odczyt wymaga łączności WinRM i odpowiednich praw do dzienników.

### Diagnostyka sieci
Testy wykonywane z komputera administratora do wskazanego hosta: rozwiązywanie DNS, ICMP/ping, WinRM HTTP/HTTPS oraz wybrane porty TCP (domyślnie 5985, 5986, 445 i 3389). Lista portów jest edytowalna. Wynik pomaga odróżnić problem DNS, brak odpowiedzi ICMP i niedostępność konkretnej usługi TCP. Brak odpowiedzi na ping sam w sobie nie oznacza awarii hosta, ponieważ ICMP może być blokowany przez zaporę.

### Serwery
Kontrola stanu serwerów, usług automatycznych, dysków, certyfikatów i informacji związanych z restartem. Dostępna jest kontrola przed i po pracach serwisowych (Pre-Check / Post-Check), pozwalająca porównać stan wybranych usług.

### Aktualizacje Windows
Skanowanie komputerów, przegląd dostępnych poprawek, wybór aktualizacji i kontrolowana instalacja na wskazanych urządzeniach.

Instalacja wykorzystuje Windows Update Agent na komputerze docelowym. Aplikacja tworzy jednorazowe zadanie Harmonogramu zadań uruchamiane jako SYSTEM. Pliki robocze zadania są umieszczane na czas wykonania w katalogu z ograniczonymi uprawnieniami.

**AdminPanel nie wykonuje automatycznego restartu komputera po instalacji aktualizacji.** Informacja o wymaganym restarcie jest zwracana administratorowi.

### Zgodność Windows Update
Prezentuje informacje o stanie aktualizacji, oczekujących poprawkach i wymaganych restartach.

### Zasady grupy (GPO)
Odczyt zasad grupy w domenie i ich powiązań z jednostkami OU. Moduł służy do przeglądu i analizy konfiguracji, nie jest edytorem zasad GPO.

### Audyt bezpieczeństwa AD
Odczytowa kontrola wybranych obszarów bezpieczeństwa Active Directory, m.in. kont uprzywilejowanych, ustawień haseł, Kerberos i nieaktywnych obiektów. Ustalenia są prezentowane z poziomem ważności i wymagają oceny administratora.

### Windows LAPS
Sprawdzanie stanu danych Windows LAPS w AD oraz – przy odpowiednich uprawnieniach – odczyt hasła lokalnego administratora wskazanego komputera. Próba i wynik odczytu są rejestrowane w audycie, ale sama wartość hasła nie jest zapisywana w dzienniku.

### Okna serwisowe i konsola zadań
Definiowanie okien serwisowych, zakresu komputerów, czasu trwania i cykliczności. Konsola zadań prezentuje kolejkę operacji, ich stan, postęp i historię. Zadania oczekujące są odróżniane od aktualnie wykonywanych; pulpit główny pokazuje liczbę tych drugich. Domyślny limit równoległości operacji zdalnych wynosi 5. Anulowanie pozycji oczekującej usuwa ją z wykonania; anulowanie zadania już uruchomionego zależy od obsługi tokenu anulowania przez daną operację. Nie każdą rozpoczętą czynność zdalną można bezpiecznie przerwać.

### Historia i logi
Rejestr działań administracyjnych: czas, użytkownik Windows, rodzaj operacji, cel, status i opis. Dane są przechowywane lokalnie w SQLite.

### Konfiguracja i stan środowiska
Konfiguracja kontrolera domeny, bazy wyszukiwania AD, filtrów OU, progów alertowych i limitu zadań. Kontrola środowiska sprawdza lokalne składniki potrzebne do pracy aplikacji i prezentuje braki lub ostrzeżenia.

### O programie
Okno informacyjne prezentuje nazwę produktu, wersję 1.0 i autora: Rafał Bonna.

## 2. Architektura i technologie

| Obszar | Technologia |
|---|---|
| Interfejs | WPF, XAML |
| Język | C# |
| Platforma | .NET 10 for Windows |
| Wzorzec | MVVM |
| MVVM | CommunityToolkit.Mvvm 8.4.0 |
| Wstrzykiwanie zależności | Microsoft.Extensions.DependencyInjection |
| Host i konfiguracja | Microsoft.Extensions.Hosting |
| Baza lokalna | SQLite |
| Dostęp do SQLite | Microsoft.Data.Sqlite.Core 10.0.0 |
| Operacje administracyjne | Windows PowerShell 5.1 |
| Zarządzanie AD | RSAT – ActiveDirectory |
| Zarządzanie GPO | RSAT – GroupPolicy |
| Zdalna administracja | WinRM / PowerShell Remoting / CIM |
| Aktualizacje | Windows Update Agent (COM) |

### Struktura repozytorium

~~~text
AdminPanel/
├── AdminPanel.slnx
├── src/
│   └── AdminPanel.Wpf/
│       ├── App.xaml, App.xaml.cs
│       ├── MainWindow.xaml, MainWindow.xaml.cs
│       ├── AboutWindow.xaml
│       ├── AdminPanel.Wpf.csproj
│       ├── appsettings.json
│       ├── Models/       # modele danych
│       ├── Services/     # logika usług i integracje
│       ├── ViewModels/   # logika prezentacji MVVM
│       ├── Views/        # widoki i okna
│       ├── Scripts/      # skrypty PowerShell
│       └── Properties/PublishProfiles/
└── README.md
~~~

Warstwa WPF odpowiada za interfejs. ViewModele koordynują prezentację i wywołania usług. Usługi realizują logikę aplikacji, dostęp do SQLite i uruchamianie skryptów PowerShell. Skrypty z katalogu Scripts są kopiowane do katalogu wynikowego i publikacyjnego.

### PowerShell
Aplikacja uruchamia skrypty w osobnym procesie Windows PowerShell 5.1. Skrypty są przechowywane w katalogu aplikacji Scripts, a pliki tymczasowe w profilu użytkownika, w katalogu:

~~~text
%LOCALAPPDATA%\AdminPanel\TemporaryScripts
~~~

Runner weryfikuje lokalizację uruchamianego pliku i dopuszcza skrypty z katalogu aplikacji lub kontrolowanego katalogu tymczasowego. Obsługuje kodowanie UTF-8 z BOM, istotne dla polskich znaków w Windows PowerShell 5.1.

Nie należy wymuszać obejścia zasad wykonywania skryptów. Przy AllSigned, AppLocker, WDAC lub innej polityce kontroli kodu wdrożenie musi być z nią zgodne.

### Lokalna baza danych
Baza jest tworzona automatycznie przy pierwszym uruchomieniu. Domyślna lokalizacja:

~~~text
%LOCALAPPDATA%\AdminPanel\AdminPanel.db
~~~

Baza przechowuje m.in. wpisy audytowe, ustawienia, kolejkę zadań, okna serwisowe, pamięć podręczną pulpitu i inwentaryzacji, szablony użytkowników oraz zapisane fragmenty PowerShell. Jest lokalna dla profilu użytkownika – nie jest centralną bazą współdzieloną pomiędzy administratorami.

## 3. Wymagania środowiskowe

### Komputer administratora
- Windows 10 lub Windows 11 obsługujący .NET 10.
- .NET 10 Desktop Runtime, jeśli użyto publikacji framework-dependent.
- Zalecana architektura x64.
- Windows PowerShell 5.1.
- Dostęp do sieci domenowej i DNS.
- Odpowiednie uprawnienia Windows i AD do planowanych operacji.

### Składniki RSAT
W zależności od wykorzystywanych funkcji wymagane mogą być moduły:
- ActiveDirectory – zarządzanie i odczyt obiektów AD;
- GroupPolicy – odczyt zasad grupy;
- LAPS – odczyt danych Windows LAPS.

Sprawdzenie dostępności:

~~~powershell
Get-Module -ListAvailable ActiveDirectory, GroupPolicy, LAPS
~~~

Brak danego modułu może ograniczyć powiązane funkcje, nawet jeśli sama aplikacja uruchamia się poprawnie.

### Domena i komputery docelowe
W zależności od funkcji:
- komputery muszą być rozwiązywalne przez DNS i osiągalne w sieci;
- WinRM / PowerShell Remoting musi być skonfigurowany i dozwolony przez polityki organizacji;
- CIM/WMI musi być dostępne z komputera administratora;
- zapory systemowe i urządzenia sieciowe muszą dopuszczać wymagany ruch;
- konto musi mieć odpowiednie prawa na komputerach docelowych;
- operacje AD wymagają praw odczytu lub modyfikacji odpowiednich obiektów;
- odczyt haseł LAPS wymaga jawnie delegowanych uprawnień;
- odczyt GPO wymaga modułu GroupPolicy i dostępu do danych domenowych.

Samo członkostwo w grupie administratorów lokalnych nie zapewnia uprawnień do wszystkich operacji w AD.

### Windows Update i łączność
Skanowanie i instalacja wymagają działającego Windows Update Agent na komputerze docelowym oraz dostępu do skonfigurowanego źródła aktualizacji. Instalacja zdalna korzysta z WinRM i Harmonogramu zadań. Konto zdalne musi mieć prawa do utworzenia i uruchomienia zadania oraz przygotowania katalogu roboczego.

Należy zweryfikować DNS, dostęp do kontrolerów domeny, WinRM/PowerShell Remoting (domyślnie HTTP 5985 lub HTTPS 5986, zależnie od konfiguracji) oraz ruch wymagany przez CIM/WMI. Nie należy otwierać wszystkich portów ani wyłączać zapory – reguły powinny być ograniczone do wymaganych hostów i kierunków.

## 4. Konfiguracja

Podstawowy plik konfiguracyjny:

~~~text
src/AdminPanel.Wpf/appsettings.json
~~~

| Sekcja | Ustawienie | Znaczenie |
|---|---|---|
| Application | Name | Nazwa aplikacji |
| Application | ExpectedWorkstationCount | Oczekiwana liczba stacji |
| Application | DefaultMaxConcurrentRemoteTasks | Domyślny limit zadań zdalnych |
| Application | UseCurrentWindowsIdentity | Używanie bieżącej tożsamości Windows |
| ActiveDirectory | DomainController | Opcjonalny kontroler domeny |
| ActiveDirectory | SearchBase | Opcjonalna baza wyszukiwania AD (DN) |
| ActiveDirectory | ServerOuFilter | Filtr OU dla serwerów |
| ActiveDirectory | DisabledUsersOu | OU używana w procesach dotyczących wyłączonych kont |
| Alerts | DiskWarningThresholdPercent | Próg ostrzeżenia wolnego miejsca |
| Alerts | CertificateExpiryDays | Próg ostrzeżenia o wygasaniu certyfikatu |
| Alerts | InactiveAccountDays | Próg nieaktywności konta |
| Tools | RemoteDesktopClientPath | Ścieżka do klienta pulpitu zdalnego |
| PowerShell | WindowsPowerShellPath | Ścieżka do Windows PowerShell |
| PowerShell | PowerShell7Path | Ścieżka do PowerShell 7 |
| Storage | DatabaseFileName | Nazwa lokalnej bazy SQLite |
| Audit | RecentEntriesLimit | Limit ostatnich wpisów audytowych |

Przykładowa konfiguracja:

~~~json
{
  "Application": {
    "Name": "AdminPanel",
    "Environment": "Domain",
    "ExpectedWorkstationCount": 50,
    "DefaultMaxConcurrentRemoteTasks": 5,
    "UseCurrentWindowsIdentity": true
  },
  "ActiveDirectory": {
    "DomainController": "",
    "SearchBase": "",
    "ServerOuFilter": "",
    "DisabledUsersOu": ""
  },
  "Storage": {
    "DatabaseFileName": "AdminPanel.db"
  }
}
~~~

Pusty DomainController pozwala skryptom korzystać z mechanizmu wykrywania lub domyślnego wyboru kontrolera domeny. Wartości DN i nazwy kontrolerów należy podawać zgodnie z rzeczywistą strukturą organizacji.

Część ustawień jest dodatkowo zapisywana w lokalnej bazie SQLite. Zmiany wprowadzone z poziomu aplikacji mogą być wczytywane z bazy przy kolejnym uruchomieniu. Nie należy umieszczać w appsettings.json haseł, tokenów ani innych sekretów.

## 5. Kompilacja i publikacja

### Przygotowanie środowiska developerskiego
1. Zainstaluj Visual Studio z obsługą tworzenia aplikacji .NET Desktop (WPF).
2. Zainstaluj .NET 10 SDK.
3. Pobierz repozytorium i przejdź na właściwą gałąź.
4. Otwórz AdminPanel.slnx.
5. Przywróć pakiety NuGet.
6. Skompiluj rozwiązanie w konfiguracji Release.

~~~powershell
dotnet --info
dotnet restore .\AdminPanel.slnx
dotnet build .\AdminPanel.slnx -c Release
~~~

### Publikacja do katalogu
Projekt zawiera profil:

~~~text
src/AdminPanel.Wpf/Properties/PublishProfiles/FolderProfile.pubxml
~~~

Profil publikuje konfigurację Release do katalogu folderowego. Wartość PublishDir w profilu wskazuje lokalną ścieżkę środowiska developerskiego. Przed użyciem na innym komputerze należy ją zmienić albo wskazać katalog docelowy w Visual Studio.

Przykładowa publikacja dla Windows x64, zależna od zainstalowanego .NET 10 Desktop Runtime:

~~~powershell
dotnet publish .\src\AdminPanel.Wpf\AdminPanel.Wpf.csproj -c Release -r win-x64 --self-contained false -o .\publish
~~~

Jeśli na komputerze docelowym nie ma odpowiedniego runtime, aplikacja framework-dependent nie uruchomi się. Publikację samowystarczalną należy przygotować świadomie, uwzględniając większy rozmiar pakietu i test na komputerze docelowym.

Do wdrożenia należy przenieść cały katalog publikacyjny, a nie tylko plik EXE. W szczególności wymagane są pliki aplikacji, appsettings.json, katalog Scripts z wymaganymi skryptami PowerShell i pozostałe pliki wygenerowane przez publikację. Nie należy usuwać katalogu Scripts.

## 6. Wdrożenie na komputerze administratora

1. Przygotuj katalog, np. C:\Tools\AdminPanel.
2. Skopiuj do niego całą zawartość katalogu publish.
3. Dostosuj appsettings.json do domeny i struktury OU.
4. Upewnij się, że komputer ma .NET 10 Desktop Runtime, jeśli użyto publikacji framework-dependent.
5. Zainstaluj wymagane składniki RSAT.
6. Skonfiguruj WinRM, CIM i reguły zapory zgodnie z polityką organizacji.
7. Zweryfikuj uprawnienia konta administratora.
8. Uruchom AdminPanel.exe.
9. Otwórz moduł „Stan środowiska” i sprawdź zgłoszone braki.
10. Najpierw przetestuj operacje odczytowe i działania na wybranych komputerach testowych.

Aplikacja tworzy katalog danych użytkownika automatycznie:

~~~text
%LOCALAPPDATA%\AdminPanel\AdminPanel.db
~~~

Log błędów krytycznych aplikacji:

~~~text
%LOCALAPPDATA%\AdminPanel\crash.log
~~~

### Aktualizacja istniejącej instalacji
1. Zamknij AdminPanel.
2. Wykonaj kopię zapasową lokalnej bazy AdminPanel.db.
3. Przygotuj nową publikację i zweryfikuj jej zawartość.
4. Zastąp pliki aplikacji nowymi, zachowując konfigurację lokalną, jeśli była modyfikowana.
5. Nie usuwaj katalogu danych użytkownika, jeśli chcesz zachować audyt, ustawienia, kolejkę i szablony.
6. Uruchom aplikację i sprawdź „Stan środowiska”.

Przed aktualizacją należy upewnić się, że nowa wersja jest zgodna ze schematem istniejącej bazy. Inicjalizator wykonuje migracje przewidziane w kodzie, ale kopia zapasowa pozostaje zalecana.

## 7. Lista kontrolna pierwszego uruchomienia

- [ ] System Windows i właściwy .NET Desktop Runtime.
- [ ] Aplikacja uruchamia się bez błędu.
- [ ] Windows PowerShell 5.1 jest dostępny.
- [ ] W katalogu publikacyjnym znajduje się katalog Scripts z wymaganymi plikami.
- [ ] Moduł ActiveDirectory jest dostępny.
- [ ] Moduł GroupPolicy jest dostępny, jeśli będzie używany GPO.
- [ ] Moduł LAPS jest dostępny, jeśli będzie używany odczyt LAPS.
- [ ] Komputer administratora ma łączność z kontrolerem domeny.
- [ ] WinRM i CIM działają do wybranych komputerów testowych.
- [ ] Uprawnienia konta zweryfikowano dla konkretnych operacji.
- [ ] Ustawiono kontroler domeny, SearchBase i filtry OU, jeśli są wymagane.
- [ ] Wykonano test odczytu AD.
- [ ] Wykonano test inwentaryzacji pojedynczej stacji.
- [ ] Wykonano test skanowania Windows Update.
- [ ] Sprawdzono zapis wpisów w historii i lokalnej bazie SQLite.

## 8. Bezpieczeństwo i dobre praktyki

1. **Zasada najmniejszych uprawnień.** Używaj konta z delegowanymi prawami wymaganymi przez konkretne moduły.
2. **Oddziel odczyt od modyfikacji.** Najpierw weryfikuj dane i zakres operacji.
3. **Testuj na obiektach testowych.** Dotyczy to offboardingu, zmian członkostwa grup, instalacji aktualizacji i działań serwisowych.
4. **Kontroluj zasięg operacji.** Sprawdzaj listę komputerów, użytkowników i aktualizacji przed wykonaniem operacji zbiorczej.
5. **Nie wyłączaj zabezpieczeń systemowych.** Nie wyłączaj globalnie zapory, ESET/EDR, AppLocker, WDAC ani mechanizmów kontroli skryptów w celu uruchomienia aplikacji.
6. **Nie wymuszaj ExecutionPolicy Bypass.** Polityka wykonywania skryptów powinna być zgodna z GPO i zasadami organizacji. Przy AllSigned należy podpisać skrypty i wdrożyć zaufane certyfikaty.
7. **Mark of the Web.** Pliki pobrane z Internetu mogą mieć znacznik Zone.Identifier. Przed odblokowaniem pliku należy zweryfikować jego pochodzenie i integralność.
8. **Chroń bazę lokalną.** SQLite zawiera dane audytowe i administracyjne. Dostęp do katalogu profilu powinien być ograniczony zgodnie z polityką organizacji.
9. **Chroń dane LAPS.** Nie kopiuj haseł do logów, plików tekstowych ani zgłoszeń. Odczyt wykonuj tylko w uzasadnionych przypadkach.
10. **Wykonuj kopie zapasowe.** Przed aktualizacją aplikacji zabezpiecz lokalną bazę.
11. **Weryfikuj wyniki.** Błąd komunikacji nie oznacza, że operacja nie została wykonana. Przed ponowieniem sprawdź stan obiektu lub systemu docelowego.
12. **Oceniaj wyniki audytu.** Ustalenia wymagają oceny administratora i kontekstu organizacji.

## 9. Diagnostyka

| Objaw | Co sprawdzić |
|---|---|
| Aplikacja nie uruchamia się | .NET 10 Desktop Runtime, kompletność katalogu publikacyjnego, appsettings.json, crash.log |
| Brak funkcji AD | Moduł RSAT ActiveDirectory, dostęp do domeny, uprawnienia, kontroler domeny |
| Brak danych GPO | Moduł GroupPolicy, łączność z DC i uprawnienia odczytu |
| Brak danych LAPS | Moduł LAPS, konfiguracja Windows LAPS i delegowane prawa odczytu |
| Komputer zdalny jest niedostępny | DNS, routing, WinRM, CIM/WMI, zapora i uprawnienia |
| Błąd instalacji aktualizacji | Windows Update Agent, źródło aktualizacji, WinRM, Harmonogram zadań i uprawnienia |
| Skrypt nie uruchamia się | ExecutionPolicy/GPO, podpis skryptu, AppLocker/WDAC, MOTW, obecność pliku w Scripts |
| Nieprawidłowe polskie znaki | Kodowanie plików PowerShell; skrypty projektu powinny być UTF-8 z BOM |
| Brak zapisu do bazy | Uprawnienia do %LOCALAPPDATA%\AdminPanel, miejsce na dysku i stan pliku SQLite |

Przykładowe testy WinRM z komputera administratora:

~~~powershell
Test-WSMan NAZWA-KOMPUTERA
Test-NetConnection NAZWA-KOMPUTERA -Port 5985
~~~

Port 5985 jest przykładem dla WinRM HTTP. Jeśli środowisko korzysta z HTTPS, należy zweryfikować konfigurację i port 5986.

Test modułu AD:

~~~powershell
Import-Module ActiveDirectory
Get-ADDomain
Get-ADComputer -Filter * -ResultSetSize 5
~~~

Test modułu GPO:

~~~powershell
Import-Module GroupPolicy
Get-GPO -All | Select-Object -First 5 DisplayName, Id
~~~

## 10. Dane, prywatność i ograniczenia

- AdminPanel jest aplikacją desktopową, a nie usługą centralną ani serwerem zarządzania.
- Dane lokalne i audyt są przechowywane w profilu użytkownika Windows, w bazie SQLite.
- Aplikacja korzysta z bieżącej tożsamości Windows; nie posiada własnego mechanizmu kont i haseł.
- Operacje na komputerach zdalnych wymagają dostępności odpowiednich usług i uprawnień.
- Zakres danych zależy od uprawnień konta i konfiguracji domeny.
- Odczyt danych wrażliwych, np. haseł LAPS, podlega odrębnym uprawnieniom.
- Instalacja aktualizacji nie oznacza automatycznego restartu komputera.
- Aplikacja nie zastępuje systemu kopii zapasowych, platformy zarządzania poprawkami, SIEM ani pełnego systemu monitoringu.

## 11. Informacje o wersji i licencji

| Pole | Wartość |
|---|---|
| Produkt | AdminPanel – Zarządzanie infrastrukturą IT |
| Wersja | 1.0 |
| Autor | Rafał Bonna |
| Platforma | Windows x64 |
| Framework | .NET 10 WPF |
| Baza danych | SQLite |

W repozytorium nie określono odrębnej licencji open source. Przed publiczną dystrybucją należy ustalić warunki licencjonowania, prawa do użytych zależności oraz zasady udostępniania aplikacji.

---

*Dokumentacja projektu AdminPanel. W przypadku rozbieżności pierwszeństwo ma aktualna implementacja w kodzie źródłowym.*
