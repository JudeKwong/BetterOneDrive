using System.Text.Json;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Auth;

public sealed class AccountCatalog
{
    public List<SavedAccountInfo> Accounts { get; set; } = [];

    public string? ActiveAccountId { get; set; }
}

/// <summary>
/// Persists the list of saved accounts (metadata only, no tokens) to accounts.json in the local
/// application data directory. Tokens live in per-account encrypted session files.
/// </summary>
public sealed class AccountCatalogStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _file;
    private readonly object _sync = new();

    public AccountCatalogStore(string filePath)
    {
        _file = filePath;
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    public AccountCatalog Load()
    {
        lock (_sync)
        {
            try
            {
                if (!File.Exists(_file))
                {
                    return new AccountCatalog();
                }

                return JsonSerializer.Deserialize<AccountCatalog>(File.ReadAllText(_file), JsonOptions)
                       ?? new AccountCatalog();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Core.Services.AppLog.Error("Could not read accounts.json; saved accounts were ignored.", ex);
                return new AccountCatalog();
            }
        }
    }

    public void Save(AccountCatalog catalog)
    {
        lock (_sync)
        {
            try
            {
                var directory = Path.GetDirectoryName(_file);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var temp = _file + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(catalog, JsonOptions));
                File.Move(temp, _file, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Core.Services.AppLog.Error("Could not save accounts.json.", ex);
            }
        }
    }
}
