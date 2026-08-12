using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Forms; // FolderBrowserDialog (WPF has no built-in equivalent)

namespace ArmorSync;

/// <summary>Wraps a folder's id alongside its human-readable status line, so FoldersList
/// can bind to Display for the UI while RemoveFolder_Click still gets the real Id to delete.</summary>
public record FolderListItem(string Id, string Display)
{
    public override string ToString() => Display;
}

public partial class MainWindow : Window
{
    private readonly SyncthingManager _syncthing = new();
    private SyncthingApiClient? _api;
    private readonly AppSettings _settings = AppSettings.Load();

    // Fixed, shared folder ID for the guided Fluffy setup — everyone following this flow
    // lands on the same ID automatically, no need to coordinate a matching label by hand.
    private const string FluffyFolderId = "armorsync-mhwilds-fluffy";
    private const string FluffyFolderLabel = "MH Wilds Mods (Fluffy)";

    // name -> deviceId, kept in memory + reflected in FriendsList
    private readonly Dictionary<string, string> _friends = new();

    // When "only sync specific files" is checked, holds the chosen absolute file paths
    // (all must live under whatever folder gets picked in FolderPathBox).
    private List<string> _specificFiles = new();

    // Whole folders to include recursively (e.g. "Mods\"), so new files added later
    // (like a newly installed mod) are automatically included without re-selecting.
    private List<string> _specificDirs = new();

    public MainWindow()
    {
        InitializeComponent();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Starting Syncthing (first launch can take a few seconds)...";
            await _syncthing.StartAsync();

            _api = new SyncthingApiClient(_syncthing.GuiAddress, _syncthing.ApiKey!);

            var myId = await _api.GetMyDeviceIdAsync();
            MyDeviceIdBox.Text = myId;

            StatusText.Text = "Syncthing running.";
            await RefreshFoldersAsync();

            if (!string.IsNullOrWhiteSpace(_settings.FluffyMhWildsPath))
            {
                FluffyPathBox.Text = _settings.FluffyMhWildsPath;
                ValidateFluffyFolder(_settings.FluffyMhWildsPath);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Failed to start Syncthing: {ex.Message}";
            System.Windows.MessageBox.Show(ex.Message, "ArmorSync - Startup Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _syncthing.Dispose();
    }

    private void CopyDeviceId_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(MyDeviceIdBox.Text))
            System.Windows.Clipboard.SetText(MyDeviceIdBox.Text);
    }

    private async void AddFriend_Click(object sender, RoutedEventArgs e)
    {
        if (_api is null) return;

        var name = FriendNameBox.Text.Trim();
        var id = FriendIdBox.Text.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id))
        {
            System.Windows.MessageBox.Show("Enter both a name and a device ID.", "ArmorSync");
            return;
        }

        try
        {
            await _api.AddDeviceAsync(id, name);
            _friends[name] = id;
            RefreshFriendsListBox();
            FriendNameBox.Clear();
            FriendIdBox.Clear();
            StatusText.Text = $"Added friend '{name}'. Now share your synced folders with them.";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not add friend: {ex.Message}", "ArmorSync",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshFriendsListBox()
    {
        FriendsList.ItemsSource = null;
        FriendsList.ItemsSource = _friends.Select(kv => $"{kv.Key}  —  {kv.Value}").ToList();
    }

    private void SpecificFilesCheck_Changed(object sender, RoutedEventArgs e)
    {
        SpecificFilesPanel.Visibility = SpecificFilesCheck.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (SpecificFilesCheck.IsChecked != true)
        {
            _specificFiles.Clear();
            _specificDirs.Clear();
            SpecificFilesSummary.Text = "";
        }
    }

    private void ChooseSpecificFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the file(s) to sync",
            Multiselect = true,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true) return;

        _specificFiles.AddRange(dialog.FileNames);
        UpdateSpecificSelectionUi();
    }

    private void ChooseSpecificFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose a folder to include entirely (e.g. your Mods folder) — everything in it, including files added later, will sync.",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        _specificDirs.Add(dialog.SelectedPath);
        UpdateSpecificSelectionUi();
    }

    private void UpdateSpecificSelectionUi()
    {
        var allPaths = _specificFiles.Concat(_specificDirs).ToList();
        var commonRoot = FindCommonAncestorDirectory(allPaths);

        if (commonRoot is null)
        {
            System.Windows.MessageBox.Show(
                "Couldn't find a common folder containing everything selected (are they on different drives?).",
                "ArmorSync", MessageBoxButton.OK, MessageBoxImage.Warning);
            _specificFiles.Clear();
            _specificDirs.Clear();
            SpecificFilesSummary.Text = "";
            return;
        }

        FolderPathBox.Text = commonRoot;
        if (string.IsNullOrWhiteSpace(FolderLabelBox.Text))
            FolderLabelBox.Text = new DirectoryInfo(commonRoot).Name;

        var parts = new List<string>();
        if (_specificFiles.Count > 0) parts.Add($"{_specificFiles.Count} file(s)");
        if (_specificDirs.Count > 0) parts.Add($"{_specificDirs.Count} folder(s): {string.Join(", ", _specificDirs.Select(Path.GetFileName))}");
        SpecificFilesSummary.Text = string.Join(", ", parts);
    }

    /// <summary>
    /// Common ancestor across a mix of file paths and directory paths. For a directory
    /// input, its own path is used directly (not its parent) — Path.GetDirectoryName on
    /// a directory path returns its parent, which would be wrong here.
    /// </summary>
    private static string? FindCommonAncestorDirectory(List<string> paths)
    {
        if (paths.Count == 0) return null;

        var anchors = paths.Select(p => Directory.Exists(p) ? p : (Path.GetDirectoryName(p) ?? "")).ToList();
        var common = anchors[0];

        foreach (var anchor in anchors.Skip(1))
        {
            while (!anchor.StartsWith(common, StringComparison.OrdinalIgnoreCase))
            {
                common = Path.GetDirectoryName(common) ?? "";
                if (string.IsNullOrEmpty(common)) return null;
            }
        }

        return common;
    }

    /// <summary>
    /// Writes (or replaces) a .stignore file in the sync root that ignores everything
    /// except the given files/directories. Syncthing needs every ancestor directory
    /// explicitly un-ignored too — a bare "!path/to/file" is not enough once a catch-all
    /// "*" exists, since an ignored directory is never scanned into in the first place.
    /// Directories get a trailing "/**" pattern so anything added to them later
    /// (e.g. a newly installed mod) is automatically included without editing this file again.
    /// </summary>
    private static void WriteWhitelistStIgnore(string rootPath, List<string> absoluteFilePaths, List<string> absoluteDirPaths)
    {
        var lines = new List<string>();
        var seenDirs = new HashSet<string>();

        void UnignoreAncestors(string relative)
        {
            var parts = relative.Split('/');
            var accumulated = "";
            for (int i = 0; i < parts.Length - 1; i++)
            {
                accumulated += "/" + parts[i];
                if (seenDirs.Add(accumulated))
                    lines.Add($"!{accumulated}");
            }
        }

        foreach (var absPath in absoluteFilePaths)
        {
            var relative = Path.GetRelativePath(rootPath, absPath).Replace('\\', '/');
            UnignoreAncestors(relative);
            lines.Add($"!/{relative}");
        }

        foreach (var absDir in absoluteDirPaths)
        {
            var relative = Path.GetRelativePath(rootPath, absDir).Replace('\\', '/');
            UnignoreAncestors(relative + "/x"); // reuse ancestor logic for the dir's own parents
            lines.Add($"!/{relative}");
            lines.Add($"!/{relative}/**"); // everything inside, including future additions
        }

        // Catch-all: ignore everything not explicitly whitelisted above.
        lines.Add("*");

        File.WriteAllLines(Path.Combine(rootPath, ".stignore"), lines);
    }

    private void LocateFluffyFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select your Fluffy Mod Manager's Games\\MonsterHunterWilds folder " +
                           "(the one containing Mods, installed.ini, Backup, etc.)",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        FluffyPathBox.Text = dialog.SelectedPath;
        _settings.FluffyMhWildsPath = dialog.SelectedPath;
        _settings.Save();

        ValidateFluffyFolder(dialog.SelectedPath);
    }

    /// <summary>
    /// Checks the chosen folder actually looks like a Fluffy MH Wilds folder (has Mods
    /// and/or installed.ini) and updates the validation text + enables the sync button
    /// accordingly. Doesn't hard-require both — some people may not have installed.ini
    /// yet if they haven't enabled any mods through Fluffy at all.
    /// </summary>
    private void ValidateFluffyFolder(string path)
    {
        var hasMods = Directory.Exists(Path.Combine(path, "Mods"));
        var hasInstalledIni = File.Exists(Path.Combine(path, "installed.ini"));
        var hasPresets = Directory.Exists(Path.Combine(path, "Presets"));

        if (!hasMods && !hasInstalledIni)
        {
            FluffyValidationText.Text = "⚠ This doesn't look like a Fluffy game folder — no 'Mods' folder or 'installed.ini' found here.";
            FluffyValidationText.Foreground = System.Windows.Media.Brushes.OrangeRed;
            EnableFluffySyncButton.IsEnabled = false;
            return;
        }

        var found = new List<string>();
        if (hasMods) found.Add("Mods");
        if (hasInstalledIni) found.Add("installed.ini");
        if (hasPresets) found.Add("Presets");

        FluffyValidationText.Text = $"✓ Found: {string.Join(", ", found)}. Backup/Logo/Wallpapers/cache files will be left out of the sync.";
        FluffyValidationText.Foreground = System.Windows.Media.Brushes.SeaGreen;
        EnableFluffySyncButton.IsEnabled = true;
    }

    private async void EnableFluffySync_Click(object sender, RoutedEventArgs e)
    {
        if (_api is null) return;

        var path = _settings.FluffyMhWildsPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            System.Windows.MessageBox.Show("Locate your Fluffy MH Wilds folder first.", "ArmorSync");
            return;
        }

        var files = new List<string>();
        var dirs = new List<string>();

        var installedIni = Path.Combine(path, "installed.ini");
        if (File.Exists(installedIni)) files.Add(installedIni);

        var modsDir = Path.Combine(path, "Mods");
        if (Directory.Exists(modsDir)) dirs.Add(modsDir);

        var presetsDir = Path.Combine(path, "Presets");
        if (Directory.Exists(presetsDir)) dirs.Add(presetsDir);

        if (files.Count == 0 && dirs.Count == 0)
        {
            System.Windows.MessageBox.Show("Nothing found to sync in this folder.", "ArmorSync");
            return;
        }

        try
        {
            WriteWhitelistStIgnore(path, files, dirs);
            await _api.AddFolderAsync(FluffyFolderId, FluffyFolderLabel, path, _friends.Values);

            MhWildsSyncStatus_SetText(
                $"Synced: {string.Join(", ", files.Select(Path.GetFileName).Concat(dirs.Select(Path.GetFileName)))}. " +
                "Friends following this same guided setup will automatically match up — no need to agree on a label.");

            await RefreshFoldersAsync();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not enable sync: {ex.Message}", "ArmorSync",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void MhWildsSyncStatus_SetText(string text) => StatusText.Text = text;

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose the folder to keep in sync (e.g. reframework\\autorun, or your Fluffy Mods folder)",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            FolderPathBox.Text = dialog.SelectedPath;

            if (string.IsNullOrWhiteSpace(FolderLabelBox.Text))
                FolderLabelBox.Text = new DirectoryInfo(dialog.SelectedPath).Name;
        }
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_api is null) return;

        var label = FolderLabelBox.Text.Trim();
        var path = FolderPathBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(path))
        {
            System.Windows.MessageBox.Show("Pick a folder and give it a label first.", "ArmorSync");
            return;
        }

        if (_friends.Count == 0)
        {
            var result = System.Windows.MessageBox.Show(
                "You haven't added any friends yet. Add the folder anyway? " +
                "You can share it with friends later by re-adding this folder once they're added.",
                "ArmorSync", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;
        }

        // Folder IDs must match exactly across everyone's app for Syncthing to treat them
        // as "the same folder". Derive a stable, predictable ID from the label so friends
        // can type the same label and land on the same ID without manually agreeing on one.
        var folderId = "armorsync-" + Slugify(label);

        if (SpecificFilesCheck.IsChecked == true)
        {
            if (_specificFiles.Count == 0 && _specificDirs.Count == 0)
            {
                System.Windows.MessageBox.Show("Choose at least one file or folder first.", "ArmorSync");
                return;
            }

            try
            {
                WriteWhitelistStIgnore(path, _specificFiles, _specificDirs);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Could not write .stignore: {ex.Message}", "ArmorSync",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }

        try
        {
            await _api.AddFolderAsync(folderId, label, path, _friends.Values);
            StatusText.Text = $"Folder '{label}' added. Tell your friends to add a folder with the exact same label " +
                               $"(and share this folder ID with them: {folderId}) pointing at their equivalent local path.";
            await RefreshFoldersAsync();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not add folder: {ex.Message}", "ArmorSync",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string Slugify(string input) =>
        Regex.Replace(input.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshFoldersAsync();

    private async Task RefreshFoldersAsync()
    {
        if (_api is null) return;

        try
        {
            var folders = await _api.GetFoldersAsync();
            var items = new List<FolderListItem>();

            foreach (var f in folders)
            {
                string state;
                try { state = await _api.GetFolderStateAsync(f.Id); }
                catch { state = "unknown"; }

                items.Add(new FolderListItem(f.Id, $"{f.Label}  [{state}]  —  {f.Path}"));
            }

            FoldersList.ItemsSource = items;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not refresh folder status: {ex.Message}";
        }
    }

    private async void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_api is null) return;

        if (FoldersList.SelectedItem is not FolderListItem selected)
        {
            System.Windows.MessageBox.Show("Select a folder from the list first.", "ArmorSync");
            return;
        }

        var result = System.Windows.MessageBox.Show(
            $"Stop syncing '{selected.Display}'?\n\n" +
            "This only stops Syncthing from tracking it — files already on disk (yours or your friends') are NOT deleted.",
            "ArmorSync", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes) return;

        try
        {
            await _api.RemoveFolderAsync(selected.Id);
            StatusText.Text = "Folder removed from sync.";
            await RefreshFoldersAsync();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not remove folder: {ex.Message}", "ArmorSync",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
