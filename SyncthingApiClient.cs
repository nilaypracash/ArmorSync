using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArmorSync;

public record SyncthingStatus(
    [property: JsonPropertyName("myID")] string MyId
);

public record DeviceConfig(
    [property: JsonPropertyName("deviceID")] string DeviceId,
    [property: JsonPropertyName("name")] string Name
);

public record FolderDeviceRef(
    [property: JsonPropertyName("deviceID")] string DeviceId
);

public record FolderConfig(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("devices")] List<FolderDeviceRef> Devices
);

/// <summary>
/// Talks to Syncthing's local REST API (see docs.syncthing.net/dev/rest.html).
/// All calls hit 127.0.0.1 only — this never talks to the internet directly,
/// Syncthing itself handles peer discovery and transfer.
/// </summary>
public class SyncthingApiClient
{
    private readonly HttpClient _http;

    public SyncthingApiClient(string guiAddress, string apiKey)
    {
        _http = new HttpClient
        {
            BaseAddress = new Uri($"http://{guiAddress}/rest/"),
            Timeout = TimeSpan.FromSeconds(10),
        };
        _http.DefaultRequestHeaders.Add("X-API-Key", apiKey);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<SyncthingStatus?> GetStatusAsync() =>
        await _http.GetFromJsonAsync<SyncthingStatus>("system/status");

    /// <summary>Your own device ID — share this with friends so they can add you.</summary>
    public async Task<string> GetMyDeviceIdAsync()
    {
        var status = await GetStatusAsync();
        return status?.MyId ?? throw new InvalidOperationException("Could not read Syncthing device ID.");
    }

    /// <summary>Adds (or updates) a friend as a trusted device by their Syncthing device ID.</summary>
    public async Task AddDeviceAsync(string deviceId, string displayName)
    {
        var body = new DeviceConfig(deviceId, displayName);
        var response = await _http.PutAsJsonAsync($"config/devices/{deviceId}", body);
        response.EnsureSuccessStatusCode();
    }

    public async Task<List<DeviceConfig>> GetDevicesAsync()
    {
        var devices = await _http.GetFromJsonAsync<List<DeviceConfig>>("config/devices");
        return devices ?? new List<DeviceConfig>();
    }

    /// <summary>
    /// Registers a local folder for syncing and shares it with the given friend device IDs.
    /// folderId must be identical across everyone's ArmorSync app for a given shared folder
    /// (e.g. "armorsync-autorun") — it's how Syncthing matches up "the same folder" between peers.
    /// </summary>
    public async Task AddFolderAsync(string folderId, string label, string localPath, IEnumerable<string> friendDeviceIds)
    {
        var body = new FolderConfig(
            Id: folderId,
            Label: label,
            Path: localPath,
            Type: "sendreceive",
            Devices: friendDeviceIds.Select(id => new FolderDeviceRef(id)).ToList()
        );

        var response = await _http.PutAsJsonAsync($"config/folders/{folderId}", body);
        response.EnsureSuccessStatusCode();
    }

    public async Task<List<FolderConfig>> GetFoldersAsync()
    {
        var folders = await _http.GetFromJsonAsync<List<FolderConfig>>("config/folders");
        return folders ?? new List<FolderConfig>();
    }

    /// <summary>
    /// Unshares/removes a folder from Syncthing's config. This only stops Syncthing from
    /// tracking and syncing it — it does NOT delete any files already on disk (for you or
    /// for friends who already received them).
    /// </summary>
    public async Task RemoveFolderAsync(string folderId)
    {
        var response = await _http.DeleteAsync($"config/folders/{Uri.EscapeDataString(folderId)}");
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Coarse per-folder status string (e.g. "idle", "scanning", "syncing") for a simple status label in the UI.</summary>
    public async Task<string> GetFolderStateAsync(string folderId)
    {
        using var response = await _http.GetAsync($"db/status?folder={Uri.EscapeDataString(folderId)}");
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync();
        using var doc = await JsonDocument.ParseAsync(stream);
        return doc.RootElement.TryGetProperty("state", out var state) ? state.GetString() ?? "unknown" : "unknown";
    }
}
