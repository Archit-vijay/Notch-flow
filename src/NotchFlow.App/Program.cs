using System.IO;

namespace NotchFlow.App;

public static class Program
{
    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NotchFlow", "Logs");

    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                File.AppendAllText(Path.Combine(LogDir, "crash.log"), $"[{DateTime.Now:O}] CRASH: {ex}\n");
            }
            catch { }
        }
    }
}
