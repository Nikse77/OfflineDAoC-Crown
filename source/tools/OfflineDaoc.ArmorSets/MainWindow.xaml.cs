using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace OfflineDaoc.ArmorSets.Studio;

/// <summary>
/// Owner 2026-12-12: Armor Set Studio, two tabs since 2026-12-14: Armor sets and Helms (HelmView). Armor sets, left: the owner's sets and "New set". Right: the set's name and material, its six
/// Catacombs textures (now and new), the templates to download, the PNGs to load, and Install (after a confirmation and a backup).
/// </summary>
public partial class MainWindow : Window
{
    private string _client = "";
    private ArmorWorkspace? _workspace;
    private ArmorSet? _set;          // the owner's set on screen; null for a new set
    private NewSetPlan? _plan;       // a new set with a valid name
    private List<SlotView> _slots = [];
    private bool _filling;

    public MainWindow()
    {
        InitializeComponent();
        // Owner 2026-12-12: the product version (0.2.<VERSION.STUDIO>) in the title, without the commit.
        string? version = typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0];
        if (!string.IsNullOrEmpty(version)) Title = $"Armor Set Studio {version}";
        MaterialBox.ItemsSource = ArmorCatalog.Materials.Select(m => m.Name).ToArray();
        Loaded += (_, _) => Start();
    }

    private string AppFolder => Path.Combine(_client, "app");

    private void Start()
    {
        string? client = ClientLocator.Find();
        if (client == null)
        {
            var dialog = new OpenFolderDialog { Title = "Choose the client-opendaoc folder of the install (runtime\\client-opendaoc)" };
            if (dialog.ShowDialog(this) != true || !ClientLocator.IsClient(dialog.FolderName))
            {
                MessageBox.Show(this, "No client-opendaoc folder with app\\gamedata.mpk was chosen.", "Armor Set Studio");
                Close();
                return;
            }
            client = dialog.FolderName;
        }
        _client = Path.GetFullPath(client);
        ClientLocator.Remember(_client);
        Reload(null);
        HelmsView.Start(_client);
    }

    private void Reload(string? select)
    {
        _workspace = new ArmorWorkspace(AppFolder);
        ClientText.Text = $"Client: {_client}    Reskin file: {new ArmorInstaller(_client).LooksPath}";
        var sets = _workspace.OwnerSets();
        SetsList.ItemsSource = sets.Select(s => new ListBoxItem
        {
            Content = $"{s.Name}  -  {s.Material}  -  {s.Pieces.Min(p => p.ObjectId)}-{s.Pieces.Max(p => p.ObjectId)}",
            Tag = s,
        }).ToArray();
        var item = SetsList.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((ArmorSet)i.Tag).Name == select);
        if (item != null) SetsList.SelectedItem = item;
        else ShowNewSet();
    }

    private void Log(string line) => LogBox.AppendText($"{DateTime.Now:HH:mm:ss}  {line}\r\n");

    private void Fail(Exception exception)
    {
        Log($"ERROR: {exception.Message}");
        MessageBox.Show(this, exception.Message, "Armor Set Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ----- the set on screen

    private void SetsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SetsList.SelectedItem is ListBoxItem { Tag: ArmorSet set }) ShowSet(set);
    }

    private void NewSet_Click(object sender, RoutedEventArgs e)
    {
        SetsList.SelectedItem = null;
        ShowNewSet();
    }

    /// <summary>
    /// Owner 2026-12-14: both tabs stay open, and both write gamedata.mpk. The tab shown reads the files again when the other tab
    /// (or a restore) changed them since, keeping what was on screen; the old-read guard before every write stays.
    /// </summary>
    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs || _workspace == null) return;
        if (Tabs.SelectedIndex == 0) ReadAgainIfStale();
        else HelmsView.ReadAgainIfStale();
    }

    private void ReadAgainIfStale()
    {
        if (_workspace!.ChangedOnDisk().Count > 0) Reload(_set?.Name);
    }

    private void ShowSet(ArmorSet set)
    {
        _set = set;
        _plan = null;
        _filling = true;
        NameBox.Text = set.Name;
        NameBox.IsReadOnly = false;   // owner 2026-12-12: typing a new name and pressing Rename renames the set
        RenameButton.Visibility = Visibility.Visible;
        RenameButton.IsEnabled = false;
        MaterialBox.SelectedItem = set.Material;
        MaterialBox.IsEnabled = false;
        _filling = false;
        CurrentButton.IsEnabled = true;
        // Owner 2026-12-12: a texture missing from mskin097.mpk is shown as missing (loading its picture puts it back), not a crash.
        _slots = set.Textures.Select(t => _workspace!.TryOwnerTexture(t.Texture) is { } now
            ? new SlotView(t.Column, t.StockTexture, _workspace.GameSize(t), Images.ToBitmap(Dds.DecodeTopLevel(now)), "Now in the game") { Texture = t.Texture }
            : new SlotView(t.Column, t.StockTexture, _workspace.GameSize(t), null, "Missing from mskin097.mpk: load the picture") { Texture = t.Texture }).ToList();
        int missing = _slots.Count(s => s.CurrentImage == null);
        if (missing > 0) Log($"{set.Name}: {missing} texture(s) missing from mskin097.mpk. Load their pictures (tools\\skins keeps the last installed ones) and Install.");
        SlotsList.ItemsSource = _slots;
        InfoText.Text = $"Editing {set.Name} ({set.Material}): items {string.Join(", ", set.Pieces.Select(p => $"{p.ObjectId} {p.Slot}"))}. " +
                        "Load the textures you want to change; the others stay as they are. To rename the set, type the new name and press Rename.";
        Refresh();
    }

    private void ShowNewSet()
    {
        _set = null;
        _plan = null;
        _filling = true;
        NameBox.Text = "";
        NameBox.IsReadOnly = false;
        RenameButton.Visibility = Visibility.Collapsed;
        MaterialBox.IsEnabled = true;
        MaterialBox.SelectedIndex = 0;
        _filling = false;
        CurrentButton.IsEnabled = false;
        BuildNewSlots();
    }

    private ArmorMaterial SelectedMaterial => ArmorCatalog.Materials[Math.Max(0, MaterialBox.SelectedIndex)];

    private void NameOrMaterial_Changed(object sender, EventArgs e)
    {
        if (_filling || _workspace == null) return;
        if (_set != null)
        {
            string typed = NameBox.Text.Trim();
            RenameButton.IsEnabled = typed != _set.Name && ArmorCatalog.IsValidName(typed);
            return;
        }
        if (sender == MaterialBox) BuildNewSlots();
        else Refresh();
    }

    private void BuildNewSlots()
    {
        if (_workspace == null) return;
        ArmorMaterial material = SelectedMaterial;
        _slots = ArmorCatalog.StockTextures(_workspace.Data, material).Select(t =>
        {
            byte[] stock = _workspace.StockTexture(t.Texture);
            return new SlotView(t.Column, t.Texture, (Dds.Width(stock), Dds.Height(stock)), Images.ToBitmap(Dds.DecodeTopLevel(stock)),
                "Stock layout");
        }).ToList();
        SlotsList.ItemsSource = _slots;
        Refresh();
    }

    /// <summary>The new set's plan from the name and the material, the slots' names, and whether Install can run.</summary>
    private void Refresh()
    {
        if (_workspace == null) return;
        if (_set == null)
        {
            _plan = null;
            string name = NameBox.Text.Trim();
            try
            {
                if (name.Length > 0) _plan = ArmorCatalog.PlanNewSet(_workspace.Data, name, SelectedMaterial);
            }
            catch (ArgumentException exception)
            {
                InfoText.Text = exception.Message;
            }
            foreach (SlotView slot in _slots)
                slot.Texture = _plan?.Textures.Single(t => t.Column == slot.Column).Texture ?? "";
            if (_plan != null)
                InfoText.Text = $"New set {_plan.Name} ({_plan.Material.Name}): items " +
                                string.Join(", ", _plan.Pieces.Select(p => $"{p.ObjectId} \"{_plan.Name} {p.Slot}\"")) +
                                ". All six textures are needed.";
            else if (name.Length == 0)
                InfoText.Text = "Name the new set (3 to 40 letters, digits, spaces, apostrophes or dashes) and choose its material.";
        }
        int loaded = _slots.Count(s => s.PngBytes != null);
        InstallButton.IsEnabled = _set != null ? loaded > 0 : _plan != null && loaded == _slots.Count;
        InstallButton.Content = _set != null ? $"Install ({loaded} of 6 textures changed)" : $"Install new set ({loaded} of 6 textures)";
    }

    // ----- templates and paintings

    private void Template_Click(object sender, RoutedEventArgs e) => SaveTemplate(current: false);

    private void Current_Click(object sender, RoutedEventArgs e) => SaveTemplate(current: true);

    private void SaveTemplate(bool current)
    {
        if (_workspace == null) return;
        string label = _set?.Name ?? (_plan?.Name ?? SelectedMaterial.Name);
        var dialog = new SaveFileDialog
        {
            Title = current ? "Save the set's current textures" : "Save the stock layouts",
            FileName = $"{ArmorInstaller.Slug(label)}-{(current ? "current" : "template")}.zip",
            Filter = "Zip|*.zip",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (File.Exists(dialog.FileName)) File.Delete(dialog.FileName);
            using ZipArchive zip = ZipFile.Open(dialog.FileName, ZipArchiveMode.Create);
            foreach (SlotView slot in _slots)
            {
                byte[] dds = current ? _workspace.OwnerTexture(slot.Texture) : _workspace.StockTexture(slot.StockTexture);
                string name = slot.Texture.Length > 0 ? slot.FileName : $"{slot.StockTexture}.png";
                using Stream stream = zip.CreateEntry(name).Open();
                Png.Save(Dds.DecodeTopLevel(dds), stream);
            }
            Log($"Saved {_slots.Count} PNGs to {dialog.FileName}");
        }
        catch (Exception exception) { Fail(exception); }
    }

    /// <summary>The slot a file is for: its name ends with the slot's stock layout ("..._pltbody01_03_m.png").</summary>
    private SlotView? SlotFor(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        return _slots.Where(s => name == s.StockTexture || name.EndsWith("_" + s.StockTexture, StringComparison.Ordinal))
            .OrderByDescending(s => s.StockTexture.Length).FirstOrDefault();
    }

    private void LoadMany(IEnumerable<(string Name, Func<byte[]> Read)> files, string source)
    {
        int count = 0;
        foreach (var (name, read) in files)
        {
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
            SlotView? slot = SlotFor(name);
            if (slot == null)
            {
                Log($"Skipped {name}: it matches no texture of this set.");
                continue;
            }
            try
            {
                slot.SetPainting(read(), name);
                count++;
            }
            catch (Exception exception) { Log($"Skipped {name}: {exception.Message}"); }
        }
        Log($"Loaded {count} PNGs from {source}.");
        Refresh();
    }

    private void LoadZip_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose a zip of PNGs", Filter = "Zip|*.zip" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(dialog.FileName);
            LoadMany(zip.Entries.Where(entry => entry.Length > 0).Select(entry => (entry.Name, (Func<byte[]>)(() =>
            {
                using var memory = new MemoryStream();
                using (Stream stream = entry.Open()) stream.CopyTo(memory);
                return memory.ToArray();
            }))).ToArray(), dialog.FileName);
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void LoadFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder with the PNGs" };
        if (dialog.ShowDialog(this) != true) return;
        LoadMany(Directory.GetFiles(dialog.FolderName, "*.png").Select(path => (Path.GetFileName(path), (Func<byte[]>)(() => File.ReadAllBytes(path)))),
            dialog.FolderName);
    }

    private void LoadSlot_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not SlotView slot) return;
        var dialog = new OpenFileDialog { Title = $"PNG for {slot.ColumnName}", Filter = "PNG|*.png" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            slot.SetPainting(File.ReadAllBytes(dialog.FileName), Path.GetFileName(dialog.FileName));
        }
        catch (Exception exception) { Fail(exception); }
        Refresh();
    }

    private void ClearSlot_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SlotView slot) slot.Clear();
        Refresh();
    }

    // ----- install and restore

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace == null) return;
        var loaded = _slots.Where(s => s.Painting != null).ToArray();
        string name = _set?.Name ?? _plan?.Name ?? "";
        try
        {
            if (GameProcess.IsRunning()) throw new InvalidOperationException("The game is running on this PC: close it before installing.");
            var paintings = loaded.ToDictionary(s => s.Texture, s => s.Painting!);
            ArmorChange change = _set != null ? _workspace.BuildEdit(_set, paintings) : _workspace.BuildNewSet(_plan!, paintings);
            byte[]? gamedata = change.Files.FirstOrDefault(f => f.RelativePath == ArmorWorkspace.GameDataPath).Bytes;
            GameData data = gamedata != null ? new GameData(Mpk.Read(gamedata)) : _workspace.Data;
            var installer = new ArmorInstaller(_client);
            string summary =
                (_set != null ? $"Change {loaded.Length} texture(s) of {name}." : $"Add the new set {name} ({_plan!.Material.Name}).") + "\n\nFiles written:\n" +
                string.Join("\n", change.Files.Select(f => $"  app\\{f.RelativePath.Replace('/', '\\')}")) + "\n" +
                string.Join("\n", loaded.Select(s => $"  tools\\skins\\{s.Texture}.png")) +
                $"\n  {ArmorInstaller.SyncList}\n  tools\\CHECKSUMS.txt\n  {installer.LooksPath}\n\n" +
                "A backup of every replaced file is made first. Install?";
            if (MessageBox.Show(this, summary, "Armor Set Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (ReadAgainIfChanged()) return;

            string backup = installer.Install(new InstallRequest(name, change.Files,
                loaded.Select(s => ($"{s.Texture}.png", s.PngBytes!)).ToArray(), OwnerLooks.Generate(data)));
            Log($"Backup: {backup}");
            Verify(name, change.Textures);
            Log($"Installed {name}: {change.Textures.Count} texture(s). The Bounty Reskin Master offers it at the next hand-over; " +
                "the LAN PCs get the files with the client update.");
            Reload(name);
        }
        catch (Exception exception) { Fail(exception); }
    }

    /// <summary>
    /// Owner 2026-12-12: renames the set on screen to the typed name: gamedata.mpk (its objects and pskins rows) and the reskin file,
    /// after a backup. Ids and textures do not change; loaded textures are not installed by a rename.
    /// </summary>
    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace == null || _set == null) return;
        string oldName = _set.Name, newName = NameBox.Text.Trim();
        try
        {
            if (GameProcess.IsRunning()) throw new InvalidOperationException("The game is running on this PC: close it before renaming.");
            ArmorChange change = _workspace.BuildRename(_set, newName);
            GameData data = new(Mpk.Read(change.Files.Single().Bytes));
            var installer = new ArmorInstaller(_client);
            string summary = $"Rename {oldName} to {newName}?\n\nItems: " +
                             string.Join(", ", _set.Pieces.Select(p => $"{p.ObjectId} \"{newName} {p.Slot}\"")) +
                             $"\n\nFiles written:\n  app\\{ArmorWorkspace.GameDataPath}\n  {ArmorInstaller.SyncList}\n  tools\\CHECKSUMS.txt\n  {installer.LooksPath}\n\n" +
                             "Ids and textures do not change. A backup of every replaced file is made first.";
            if (MessageBox.Show(this, summary, "Armor Set Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (ReadAgainIfChanged()) return;

            string backup = installer.Install(new InstallRequest($"rename-{oldName}", change.Files, [], OwnerLooks.Generate(data)));
            Log($"Backup: {backup}");
            Verify(newName, []);
            if (new ArmorWorkspace(AppFolder).OwnerSets().Any(s => s.Name == oldName))
                throw new InvalidDataException($"{oldName} is still in the new gamedata.mpk.");
            Log($"Renamed {oldName} to {newName}. The Bounty Reskin Master shows the new name at the next hand-over; " +
                "the LAN PCs get the files with the client update.");
            Reload(newName);
        }
        catch (Exception exception) { Fail(exception); }
    }

    /// <summary>Reads the written files back: the set is there, its textures are in the archive, the archive is sorted.</summary>
    /// <summary>
    /// Owner 2026-12-12: before writing, the files the change was built from must still be on disk as read. Otherwise nothing is
    /// written, the files are read again and the owner makes the change again (a change from an old read undoes later installs).
    /// </summary>
    private bool ReadAgainIfChanged()
    {
        var changed = _workspace!.ChangedOnDisk();
        if (changed.Count == 0) return false;
        string files = string.Join(", ", changed.Select(path => $"app\\{path.Replace('/', '\\')}"));
        Log($"Not installed: {files} changed since the studio read them. Read again.");
        MessageBox.Show(this, $"{files} changed since Armor Set Studio read them (another install, a restore or a client update).\n\n" +
                              "Nothing was written. The files are read again: make the change again.", "Armor Set Studio",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        Reload(_set?.Name);
        return true;
    }

    private void Verify(string name, IReadOnlyList<string> textures)
    {
        var check = new ArmorWorkspace(AppFolder);
        ArmorSet set = check.OwnerSets().SingleOrDefault(s => s.Name == name) ?? throw new InvalidDataException($"{name} is not in the new gamedata.mpk.");
        foreach (string texture in textures) check.OwnerTexture(texture);
        if (!Mpk.Read(File.ReadAllBytes(Path.Combine(AppFolder, ArmorWorkspace.OwnerArchivePath))).IsSortedAndUnique())
            throw new InvalidDataException("mskin097.mpk is not sorted.");
        if (!File.ReadAllText(new ArmorInstaller(_client).LooksPath).Contains($"{set.Pieces[0].ObjectId};"))
            throw new InvalidDataException("The reskin file does not list the set.");
        Log($"Verified: {name} has {set.Textures.Count} textures, items {set.Pieces.Min(p => p.ObjectId)}-{set.Pieces.Max(p => p.ObjectId)}.");
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var installer = new ArmorInstaller(_client);
        var backups = installer.Backups();
        if (backups.Count == 0)
        {
            MessageBox.Show(this, "No backup made by Armor Set Studio.", "Armor Set Studio");
            return;
        }
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a backup made by Armor Set Studio",
            InitialDirectory = Path.GetDirectoryName(_client),
            FolderName = backups[0],
        };
        if (dialog.ShowDialog(this) != true) return;
        string folder = dialog.FolderName;
        if (!backups.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "That folder is not a backup made by Armor Set Studio.", "Armor Set Studio");
            return;
        }
        if (MessageBox.Show(this, $"Put back every file of\n{folder}\nas it was before that install?", "Armor Set Studio",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            installer.Restore(folder);
            Log($"Restored {folder}.");
            Reload(_set?.Name);
            HelmsView.ReadAgainIfStale();
        }
        catch (Exception exception) { Fail(exception); }
    }
}
