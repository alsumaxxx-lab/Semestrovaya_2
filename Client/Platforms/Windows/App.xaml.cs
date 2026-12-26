using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;

namespace Challengers.WinUI;

public partial class App : Microsoft.Maui.MauiWinUIApplication
{
    public App() => InitializeComponent();
    protected override Microsoft.Maui.Hosting.MauiApp CreateMauiApp() =>
        Microsoft.Maui.Hosting.MauiApp.CreateBuilder().UseMauiApp<Challengers.App>().Build();
}
