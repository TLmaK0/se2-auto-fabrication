using System.Text;
using System.Text.Json.Nodes;

namespace Se2DevBridge;

/// <summary>Last lines of the game's current log: the newest *.log under %APPDATA%\SpaceEngineers2\Temp\Logs,
/// skipping the _Stats, _Mission and _Render logs. Runs off the game thread; reads with full sharing.</summary>
internal static class LogTail
{
    private const int MaxLines = 5000;
    private const long MaxBytes = 4 * 1024 * 1024;
    private static readonly string[] Excluded = ["_Stats", "_Mission", "_Render"];

    public static JsonNode Read(int lines)
    {
        lines = Math.Clamp(lines, 1, MaxLines);
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.IsPathFullyQualified(root) ? new DirectoryInfo(Path.Combine(root, "SpaceEngineers2", "Temp", "Logs")) : null;
        var file = (dir is { Exists: true } ? dir.EnumerateFiles("*.log") : [])
            .Where(f => !Excluded.Any(x => f.Name.Contains(x, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault()
            ?? throw new FileNotFoundException("no game log in %APPDATA%\\SpaceEngineers2\\Temp\\Logs");

        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = Math.Max(0, stream.Length - MaxBytes);
        stream.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: start == 0);
        var all = reader.ReadToEnd().Split('\n');
        var skip = start > 0 ? 1 : 0; // the first line read mid-file is partial
        var tail = all.Skip(skip).Select(l => l.TrimEnd('\r')).ToList();
        if (tail.Count > 0 && tail[^1].Length == 0) tail.RemoveAt(tail.Count - 1);

        var result = new JsonArray();
        foreach (var line in tail.Skip(Math.Max(0, tail.Count - lines))) result.Add(line);
        return new JsonObject { ["file"] = file.Name, ["lines"] = result };
    }
}
