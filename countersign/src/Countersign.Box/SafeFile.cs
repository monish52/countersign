using System.Text.Json;

namespace Countersign.Box;

/// <summary>Saves small files so that a power cut leaves either the old one or the new one, never half of one.</summary>
public static class SafeFile
{
    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var half = path + ".new";
        using (var f = new FileStream(half, FileMode.Create, FileAccess.Write))
        {
            JsonSerializer.Serialize(f, value, JsonSerializerOptions.Web);
            f.Flush(flushToDisk: true); // without this, Windows may still hold it only in memory
        }
        File.Move(half, path, overwrite: true);
    }

    public static T? Read<T>(string path)
        where T : class => File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonSerializerOptions.Web) : null;
}
