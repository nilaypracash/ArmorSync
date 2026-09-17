using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Xml.Linq;

namespace ArmorSync;

/// <summary>
/// Launches the bundled syncthing.exe as a hidden background process, waits for it
/// to generate its config (so we can read the API key), and shuts it down cleanly
/// when the app closes.
/// </summary>
public class SyncthingManager : IDisposable
{
    private Process? _process;

    public string ConfigDir { get; }
    public string GuiAddress { get; } = "127.0.0.1:8384";
    public string? ApiKey { get; private set; }

    public SyncthingManager()
    {
        // Keep Syncthing's config/database isolated from any existing Syncthing install
        // the user might already have, so we don't collide with it.
        ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ArmorSync", "syncthing-config");

        Directory.CreateDirectory(ConfigDir);
    }

    private string SyncthingExePath =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "syncthing", "syncthing.exe");

    /// <summary>
    /// Starts syncthing.exe headlessly and waits until the API key can be read.
    /// Throws if the binary is missing or it fails to come up within the timeout.
    /// </summary>
    public async Task StartAsync(TimeSpan? timeout = null)
    {
        if (!File.Exists(SyncthingExePath))
        {
            throw new FileNotFoundException(
                $"syncthing.exe not found at '{SyncthingExePath}'. " +
                "Download it from https://github.com/syncthing/syncthing/releases " +
                "and place it in the 'syncthing' folder next to ArmorSync.exe.");
        }

        var psi = new ProcessStartInfo
        {
            FileName = SyncthingExePath,
            Arguments = $"--no-browser --no-restart --gui-address=http://{GuiAddress} --home=\"{ConfigDir}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _process.Start();

        // First run: syncthing writes config.xml (containing the API key) within a
        // second or two of starting. Poll for it instead of guessing a fixed delay.
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        string configFile = Path.Combine(ConfigDir, "config.xml");

        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(configFile))
            {
                var key = TryReadApiKey(configFile);
                if (!string.IsNullOrEmpty(key))
                {
                    ApiKey = key;
                    await WaitForApiAsync(deadline, key);
                    return;
                }
            }

            await Task.Delay(300);
        }

        throw new TimeoutException("Syncthing did not report an API key in time. Check that it started correctly.");
    }

    private async Task WaitForApiAsync(DateTime deadline, string apiKey)
    {
        using var client = new HttpClient
        {
            BaseAddress = new Uri($"http://{GuiAddress}/rest/"),
            Timeout = TimeSpan.FromMilliseconds(500),
        };
        client.DefaultRequestHeaders.Add("X-API-Key", apiKey);

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var response = await client.GetAsync("system/status");
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // Syncthing may have written config.xml before its API listener is ready.
            }
            catch (TaskCanceledException)
            {
                // The short request timeout is expected while Syncthing is starting.
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Syncthing did not make its API available in time.");
    }

    private static string? TryReadApiKey(string configFile)
    {
        try
        {
            // config.xml can be briefly locked/mid-write right after Syncthing creates it,
            // so failures here are expected on the first couple of polls.
            using var stream = new FileStream(configFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var doc = XDocument.Load(stream);
            return doc.Root?.Element("gui")?.Element("apikey")?.Value;
        }
        catch (IOException)
        {
            return null;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    public void Stop()
    {
        if (_process is { HasExited: false })
        {
            try
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(3000);
            }
            catch
            {
                // Best-effort shutdown; nothing useful to do if this fails on app exit.
            }
        }
    }

    public void Dispose()
    {
        Stop();
        _process?.Dispose();
        GC.SuppressFinalize(this);
    }
}
