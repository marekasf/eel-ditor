using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

public class SidePanelTests
{
    private static MainWindow Open(AppSettings settings)
    {
        var window = new MainWindow(settings, []);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static double PanelWidth(MainWindow window) => window.FindControl<Grid>("MainGrid")!.ColumnDefinitions[0].Width.Value;

    private static void Click(MainWindow window, string name)
    {
        window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void TheSidePanel_CollapsesToAStrip_AndStaysSoAfterARestart()
    {
        SettingsStore.UseDirectory(TestDirs.New());
        var window = Open(new AppSettings { SidebarWidth = 300 });
        Assert.False(window.FindControl<Border>("SideStrip")!.IsVisible);

        Click(window, "SideCollapse");
        Assert.Equal(0, PanelWidth(window));
        Assert.True(window.FindControl<Border>("SideStrip")!.IsVisible);
        Assert.False(window.FindControl<Button>("SideCollapse")!.IsVisible);
        window.Close();
        Dispatcher.UIThread.RunJobs();

        var again = Open(SettingsStore.Load());
        Assert.Equal(0, PanelWidth(again));
        Click(again, "SideExpand");
        Assert.Equal(300, PanelWidth(again));
        Assert.False(again.FindControl<Border>("SideStrip")!.IsVisible);
        again.Close();
    }
}
