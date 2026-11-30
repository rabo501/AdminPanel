using CommunityToolkit.Mvvm.ComponentModel;

namespace AdminPanel.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    [ObservableProperty]
    private string welcomeText = "Witamy w AdminPanel";

    [ObservableProperty]
    private string informationText =
        "To jest początkowy pulpit aplikacji. Po skonfigurowaniu połączenia z domeną pojawią się tutaj dane o komputerach i stanie infrastruktury.";
}
