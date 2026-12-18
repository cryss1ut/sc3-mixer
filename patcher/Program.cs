using System.IO;
using System.Windows;

namespace Sc3FirmwarePatcher;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--create", var source, var folder])
        {
            try
            {
                K3Image.Load(source).Save(folder);
                return 0;
            }
            catch (PatchException error) { return error.Reason == Notice.Conflict ? 3 : 2; }
            catch (Exception error) when (FileError(error)) { return 4; }
        }

        if (args.Length > 1 || args is ["--create"]) return 1;
        var app = new Application();
        var window = new PatcherWindow();
        if (args is [var path]) window.Loaded += async (_, _) => await window.SelectFile(path);
        return app.Run(window);
    }

    internal static bool FileError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;
}
