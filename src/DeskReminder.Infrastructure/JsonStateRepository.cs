using System.Text.Json;
using System.Text.Json.Serialization;
using DeskReminder.Core;

namespace DeskReminder.Infrastructure;

public enum LoadStatus
{
    /// <summary>The primary state file was valid.</summary>
    Loaded,
    /// <summary>No state existed yet; an empty document was returned.</summary>
    Created,
    /// <summary>The primary file was missing or invalid; the backup was used. The invalid file was preserved.</summary>
    RecoveredFromBackup,
    /// <summary>Both files are invalid. Files are preserved and saving is blocked until the user acts.</summary>
    Failed,
}

/// <param name="Document">The loaded state; empty when <see cref="LoadStatus.Failed"/>.</param>
/// <param name="Message">A user-facing explanation for <see cref="LoadStatus.RecoveredFromBackup"/> and <see cref="LoadStatus.Failed"/>.</param>
public sealed record LoadResult(LoadStatus Status, StateDocument Document, string? Message = null);

/// <summary>
/// Versioned JSON persistence with atomic replace and a last-known-good backup (spec §4 "Persistence").
/// Not thread-safe: the host serializes all calls.
/// </summary>
public sealed class JsonStateRepository
{
    public const string StateFileName = "state.json";
    public const string BackupFileName = "state.backup.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        AllowOutOfOrderMetadataProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private readonly TimeProvider _clock;
    private bool _primaryValid;
    private bool _blocked;

    public JsonStateRepository(string directory, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = directory;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>%LOCALAPPDATA%\DeskReminder</summary>
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskReminder");

    public string Directory { get; }
    public string StatePath => Path.Combine(Directory, StateFileName);
    public string BackupPath => Path.Combine(Directory, BackupFileName);
    private string TempPath => StatePath + ".tmp";

    /// <summary>True after a failed load; <see cref="Save"/> refuses to overwrite the preserved files.</summary>
    public bool IsSaveBlocked => _blocked;

    public LoadResult Load()
    {
        System.IO.Directory.CreateDirectory(Directory);
        _blocked = false;
        _primaryValid = false;

        var primaryExists = File.Exists(StatePath);
        var backupExists = File.Exists(BackupPath);

        if (!primaryExists && !backupExists) return new LoadResult(LoadStatus.Created, new StateDocument());

        string? primaryError = null;
        if (primaryExists && TryRead(StatePath, out var primary, out primaryError))
        {
            _primaryValid = true;
            return new LoadResult(LoadStatus.Loaded, primary!);
        }

        string? backupError = null;
        if (backupExists && TryRead(BackupPath, out var backup, out backupError))
        {
            string message;
            if (primaryExists)
            {
                var preserved = PreserveCorrupt(StatePath);
                message = $"The reminder file was damaged ({primaryError}). Reminders were restored from the last backup. " +
                          $"The damaged file was kept as {Path.GetFileName(preserved)}.";
            }
            else
            {
                message = "The reminder file was missing. Reminders were restored from the last backup.";
            }
            return new LoadResult(LoadStatus.RecoveredFromBackup, backup!, message);
        }

        _blocked = true;
        var details = primaryExists ? $"state.json: {primaryError}" : "state.json is missing";
        if (backupExists) details += $"; backup: {backupError}";
        return new LoadResult(LoadStatus.Failed, new StateDocument(),
            $"DeskReminder could not read its reminder files ({details}). The files in {Directory} were left unchanged. " +
            "Move or repair them, then restart DeskReminder.");
    }

    /// <summary>
    /// Writes state atomically: temp file on the same volume, flushed to disk, then replaces state.json and
    /// moves the previous valid state to the backup. On failure the existing files are unchanged.
    /// </summary>
    public void Save(StateDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_blocked) throw new InvalidOperationException("Saving is blocked because the existing reminder files could not be read.");

        var errors = StateValidator.Validate(document);
        if (errors.Count > 0) throw new InvalidDataException("Refusing to save invalid state: " + string.Join(" ", errors));

        System.IO.Directory.CreateDirectory(Directory);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, Options);

        try
        {
            using (var stream = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(StatePath) && _primaryValid)
            {
                File.Replace(TempPath, StatePath, BackupPath, ignoreMetadataErrors: true);
            }
            else
            {
                // No primary, or one we never validated: keep the existing backup and preserve anything unknown.
                if (File.Exists(StatePath)) PreserveCorrupt(StatePath);
                File.Move(TempPath, StatePath);
            }
            _primaryValid = true;
        }
        catch
        {
            TryDelete(TempPath);
            throw;
        }
    }

    public static string Serialize(StateDocument document) => JsonSerializer.Serialize(document, Options);

    public static StateDocument? Deserialize(string json) => JsonSerializer.Deserialize<StateDocument>(json, Options);

    private static bool TryRead(string path, out StateDocument? document, out string? error)
    {
        try
        {
            // Accept a UTF-8 byte-order mark (added by some editors); the JSON reader rejects it otherwise.
            ReadOnlySpan<byte> bytes = File.ReadAllBytes(path);
            if (bytes.StartsWith("﻿"u8)) bytes = bytes[3..];
            document = JsonSerializer.Deserialize<StateDocument>(bytes, Options);
            var errors = StateValidator.Validate(document);
            if (errors.Count == 0)
            {
                error = null;
                return true;
            }
            error = string.Join(" ", errors.Take(3)) + (errors.Count > 3 ? $" (+{errors.Count - 3} more)" : "");
        }
        catch (JsonException ex)
        {
            error = $"not valid JSON: {ex.Message}";
        }
        catch (NotSupportedException ex)
        {
            error = $"unsupported content: {ex.Message}";
        }
        catch (IOException ex)
        {
            error = $"could not be read: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            error = $"access denied: {ex.Message}";
        }
        document = null;
        return false;
    }

    private string PreserveCorrupt(string path)
    {
        var stamp = _clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var target = Path.Combine(Directory, $"state.corrupt-{stamp}.json");
        for (var n = 2; File.Exists(target); n++)
            target = Path.Combine(Directory, $"state.corrupt-{stamp}-{n}.json");
        File.Move(path, target);
        return target;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
