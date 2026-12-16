using System.Globalization;

namespace DeskReminder.Infrastructure;

/// <summary>
/// Opt-in, size-bounded local diagnostics (spec §4: diagnostics are opt-in and bounded; avoid logging reminder
/// content). Callers must pass only event names, IDs, states and timings: never titles, notes or window titles.
/// Thread-safe. Write failures are swallowed so diagnostics never break the app.
/// </summary>
public sealed class DiagnosticLog
{
    public const long DefaultMaxFileBytes = 1024 * 1024;
    public const int DefaultMaxFiles = 7;

    private readonly object _gate = new();
    private readonly TimeProvider _clock;
    private readonly long _maxFileBytes;
    private readonly int _maxFiles;

    public DiagnosticLog(string directory, TimeProvider? clock = null, long maxFileBytes = DefaultMaxFileBytes, int maxFiles = DefaultMaxFiles)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFileBytes, 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFiles, 1);
        Directory = directory;
        _clock = clock ?? TimeProvider.System;
        _maxFileBytes = maxFileBytes;
        _maxFiles = maxFiles;
    }

    /// <summary>%LOCALAPPDATA%\DeskReminder\logs</summary>
    public static string DefaultDirectory => Path.Combine(JsonStateRepository.DefaultDirectory, "logs");

    public string Directory { get; }

    /// <summary>Off by default; mirrors the user's Settings choice.</summary>
    public bool Enabled { get; set; }

    public void Write(string eventName, string? details = null)
    {
        if (!Enabled) return;
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        var now = _clock.GetUtcNow();
        var line = string.Create(CultureInfo.InvariantCulture,
            $"{now.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ} {eventName}{(details is null ? "" : " " + details)}{Environment.NewLine}");

        lock (_gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(FileFor(now, line.Length), line);
                Prune();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public IReadOnlyList<string> Files() =>
        System.IO.Directory.Exists(Directory)
            ? System.IO.Directory.GetFiles(Directory, "diag-*.log").Order(StringComparer.Ordinal).ToList()
            : [];

    /// <summary>Today's newest file (diag-yyyyMMdd-NNN.log), or the next number once it would exceed the size cap.</summary>
    private string FileFor(DateTimeOffset now, int appendLength)
    {
        var day = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(Directory, string.Create(CultureInfo.InvariantCulture, $"diag-{day}-{n:D3}.log"));
            if (!File.Exists(candidate) || new FileInfo(candidate).Length + appendLength <= _maxFileBytes) return candidate;
        }
    }

    /// <summary>Keeps the newest files; names sort chronologically.</summary>
    private void Prune()
    {
        var files = System.IO.Directory.GetFiles(Directory, "diag-*.log").OrderDescending(StringComparer.Ordinal).ToList();
        foreach (var old in files.Skip(_maxFiles)) File.Delete(old);
    }
}
