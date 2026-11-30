using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PaperDiff.App.Services;
using PaperDiff.App.ViewModels;

namespace PaperDiff.App;

public partial class App : Application
{
    public static string[] StartupArguments { get; private set; } = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        StartupArguments = e.Args;
        // The UI is text-heavy rather than animation-heavy. Software rendering avoids loading
        // vendor D3D drivers and keeps idle memory substantially lower on Windows 11.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        ThemeManager.Apply(ThemeManager.DetectSystemDark());
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var viewModel = new MainViewModel();
        var window = new MainWindow { DataContext = viewModel };
        MainWindow = window;
        window.Show();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PaperDiff");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, "crash.log"),
                $"[{DateTimeOffset.Now:O}]\n{e.Exception}\n\n",
                System.Text.Encoding.UTF8);
        }
        catch
        {
            // A crash log is helpful but must never mask the original error.
        }

        MessageBox.Show(
            "PaperDiff 遇到未处理的错误：\n\n" + e.Exception.Message +
            "\n\n如果问题可复现，请记录操作步骤。本地崩溃日志：%LocalAppData%\\PaperDiff\\crash.log。" +
            "程序不会上传任何文档或错误信息。",
            "PaperDiff 错误",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
