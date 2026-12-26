namespace Challengers;

public class App : Application
{
    protected override Window CreateWindow(IActivationState state)
    {
        UserAppTheme = AppTheme.Dark;
        var name = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() ?? "Игрок";
        return new Window(new MainPage(name)) { Title = $"Challengers! — {name}", Width = 1200, Height = 800 };
    }
}
