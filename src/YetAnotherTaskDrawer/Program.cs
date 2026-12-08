using System.Threading;
using YetAnotherTaskDrawer.Services;

namespace YetAnotherTaskDrawer;

public static class Program
{
    public const string MutexName = "Global\\YetAnotherTaskDrawer_SingleInstance_v1";

    [STAThread]
    public static void Main(string[] args)
    {
        var (command, folderId) = ParseArgs(args);

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool isPrimaryInstance);
        if (!isPrimaryInstance)
        {
            // Fast path: never load WPF; signal primary resident process over Named Pipe and exit immediately
            var payload = command == "OPEN" && !string.IsNullOrWhiteSpace(folderId)
                ? $"OPEN:{folderId}"
                : "MANAGER";
            IpcService.SendMessage(payload);
            return;
        }

        var app = new App(command, folderId);
        app.InitializeComponent();
        app.Run();
    }

    public static (string Command, string? FolderId) ParseArgs(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--open", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                return ("OPEN", args[i + 1]);
            }
            if (string.Equals(args[i], "--manager", StringComparison.OrdinalIgnoreCase))
            {
                return ("MANAGER", null);
            }
            if (string.Equals(args[i], "--background", StringComparison.OrdinalIgnoreCase))
            {
                return ("BACKGROUND", null);
            }
        }
        return ("MANAGER", null);
    }
}
