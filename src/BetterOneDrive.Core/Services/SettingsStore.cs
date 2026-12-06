using System.Text.Json;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _file;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SettingsStore(IAppPaths paths)
    {
        Directory.CreateDirectory(paths.DataDirectory);
        _file = Path.Combine(paths.DataDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        if (!File.Exists(_file))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(_file);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not read settings.json; using defaults.", ex);
            return new AppSettings();
        }
    }
    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_file))
        {
            return new AppSettings();
        }

        try
        {
            await using var stream = File.OpenRead(_file);
            return await JsonSerializer.DeserializeAsync<AppSettings>(stream, JsonOptions, cancellationToken)
                   ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not read settings.json; using defaults.", ex);
            return new AppSettings();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            await using (var stream = File.Create(temp))
            {
                await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
            }

            File.Move(temp, _file, true);
        }
        finally
        {
            _gate.Release();
        }
    }
}