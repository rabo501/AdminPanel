# AdminPanel

Graficzny panel administracyjny w C# WPF do bezpiecznego uruchamiania operacji PowerShell w środowisku domenowym Windows.

## Etap 1 — szkielet aplikacji

Pierwszy etap zawiera strukturę rozwiązania WPF, podstawową nawigację, pulpit startowy oraz usługę uruchamiania skryptów PowerShell 5.1 z osobnego procesu. Na tym etapie aplikacja nie wykonuje jeszcze operacji administracyjnych na domenie ani aktualizacji stacji roboczych.

## Założenia

- C# / WPF i architektura MVVM.
- Operacje w kontekście aktualnie zalogowanego administratora.
- PowerShell 5.1 dla modułu ActiveDirectory/RSAT; osobny proces PowerShell 7 dla zadań, które będą go wymagały.
- Zdalne zarządzanie stacjami przez WinRM/PowerShell Remoting.
- Docelowo około 50 komputerów z Windows 10 i Windows 11.
- Windows Update wykonywany lokalnie na stacji docelowej; zdalne sterowanie i odczyt stanu przez kontrolowany mechanizm.
- SQLite do lokalnej historii i konfiguracji.
- Audyt działań, tryb podglądu (Dry Run) i potwierdzanie operacji masowych.

## Wymagania

- Windows 10/11 lub Windows Server z obsługą WPF.
- .NET 10 SDK (lub wersja zgodna z plikiem projektu).
- Visual Studio z workloadem .NET Desktop Development.
- RSAT / moduł ActiveDirectory do funkcji domenowych.
- Dostęp WinRM do zarządzanych komputerów.

## Uruchomienie

Otwórz `AdminPanel.slnx` w Visual Studio i uruchom projekt `AdminPanel.Wpf`.

## Bezpieczeństwo

Nie zapisujemy haseł administratora. Usługa PowerShell przyjmuje ścieżkę do skryptu, a nie dowolny tekst polecenia. Operacje modyfikujące domenę i stacje robocze będą rozdzielone od funkcji tylko do odczytu i będą rejestrowane.

## Plan kolejnych etapów

1. Szkielet WPF i nawigacja.
2. Warstwa konfiguracji, logowania i lokalnej bazy SQLite.
3. Odczyt domeny Active Directory: komputery, użytkownicy, grupy i OU.
4. Szczegóły stacji roboczych oraz test łączności WinRM.
5. Kolejka zadań z limitem równoległości i audytem.
6. Diagnostyka i zarządzanie Windows Update na stacjach.
7. Bezpieczne operacje administracyjne, potwierdzenia i Dry Run.
