using System.Text.Encodings.Web;
using System.Text.Json;

namespace Sc3Mixer;

internal static class UserFiles
{
    internal static string PathFor(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sc3Mixer", name);

    // Keep the previous file intact if serialization or writing fails.
    internal static void Write(string file, string text) => WriteBytes(file, System.Text.Encoding.UTF8.GetBytes(text));

    internal static void WriteBytes(string file, byte[] bytes, bool overwrite = true)
    {
        string path = Path.GetFullPath(file);
        string directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!).FullName;
        string temporary = Path.Combine(directory, $".sc3-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temporary, path, overwrite);
        }
        finally { File.Delete(temporary); }
    }
}

internal static class ProfileStore
{
    internal static string FilePath => UserFiles.PathFor("profile.json");
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static Library Load(string file) => Load(file, out _);

    internal static Library Load(string file, out bool firstRun)
    {
        firstRun = !File.Exists(file);
        if (firstRun) return Library.Default;
        return (JsonSerializer.Deserialize<Library>(File.ReadAllText(file))
            ?? throw new InvalidDataException(Tr("EmptyProfile"))).Validate();
    }

    internal static void Save(this Library library, string file) =>
        UserFiles.Write(file, JsonSerializer.Serialize(library.Validate(), Options));
}
