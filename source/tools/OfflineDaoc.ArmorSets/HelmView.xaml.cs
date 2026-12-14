using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Microsoft.Win32;

namespace OfflineDaoc.ArmorSets.Studio;

/// <summary>
/// Owner 2026-12-13: the helms section of Armor Set Studio, since 2026-12-14 the Helms tab of the main window. Left: the owner's helm looks and "New helm look". Right: the look's name
/// and layout, its one texture (now and new), the template to download, the PNG to load, the shapes to make (one helm item each,
/// all wearing the texture) and Install. A look's shapes stay once made (items in the game may wear them); more can be added.
/// </summary>
public partial class HelmView : UserControl
{
    private string _client = "";
    private ArmorWorkspace? _workspace;
    private HelmLook? _look;          // the owner's look on screen; null for a new look
    private HelmPlan? _plan;          // a new look with a valid name and at least one shape
    private RgbImage? _painting;
    private byte[]? _png;
    private readonly List<(HelmShape Shape, CheckBox Box, bool Made)> _shapes = [];
    private bool _filling;

    public HelmView()
    {
        InitializeComponent();
        LayoutBox.ItemsSource = HelmCatalog.Layouts.Select(l => l.Name).ToArray();
    }

    // A tab not shown yet is not in the window's tree: its messages belong to the main window.
    private Window? Owner => Window.GetWindow(this) ?? Application.Current?.MainWindow;

    /// <summary>The client folder is known: the helms are read for the first time.</summary>
    public void Start(string client)
    {
        _client = client;
        Reload(null);
    }

    /// <summary>
    /// Owner 2026-12-14: the tab is shown again or a backup was restored. When the files changed since they were read (an install
    /// in the sets tab, a restore), they are read again, keeping the look on screen; otherwise nothing changes.
    /// </summary>
    public void ReadAgainIfStale()
    {
        if (_client.Length == 0) return;
        if (_workspace != null && _workspace.ChangedOnDisk().Count == 0) return;
        Reload(_look?.Name);
    }

    private string AppFolder => Path.Combine(_client, "app");

    private void Reload(string? select)
    {
        _workspace = new ArmorWorkspace(AppFolder);
        LooksList.ItemsSource = _workspace.OwnerHelms().Select(l => new ListBoxItem
        {
            Content = $"{l.Name}  -  {l.Layout?.Name ?? "?"}  -  {l.Pieces.Count} helm(s)",
            Tag = l,
        }).ToArray();
        var item = LooksList.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((HelmLook)i.Tag).Name == select);
        if (item != null) LooksList.SelectedItem = item;
        else ShowNewLook();
    }

    private void Log(string line) => LogBox.AppendText($"{DateTime.Now:HH:mm:ss}  {line}\r\n");

    private void Fail(Exception exception)
    {
        Log($"ERROR: {exception.Message}");
        MessageBox.Show(Owner!, exception.Message, "Armor Set Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private HelmLayout SelectedLayout => _look?.Layout ?? HelmCatalog.Layouts[Math.Max(0, LayoutBox.SelectedIndex)];

    // ----- the look on screen

    private void LooksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LooksList.SelectedItem is ListBoxItem { Tag: HelmLook look }) ShowLook(look);
    }

    private void NewLook_Click(object sender, RoutedEventArgs e)
    {
        LooksList.SelectedItem = null;
        ShowNewLook();
    }

    private void ShowLook(HelmLook look)
    {
        _look = look;
        _plan = null;
        _filling = true;
        NameBox.Text = look.Name;
        RenameButton.Visibility = Visibility.Visible;
        RenameButton.IsEnabled = false;
        LayoutBox.SelectedItem = look.Layout?.Name;
        LayoutBox.IsEnabled = false;
        _filling = false;
        CurrentButton.IsEnabled = true;
        ClearPainting();
        byte[]? now = _workspace!.TryOwnerHelmTexture(look.Texture);
        CurrentLabel.Text = now != null ? "Now in the game" : "Missing from pskin097.mpk: load the picture";
        CurrentImage.Source = now != null ? Images.ToBitmap(Dds.DecodeTopLevel(now)) : null;
        if (now == null) Log($"{look.Name}: its texture is missing from pskin097.mpk. Load its picture (tools\\skins keeps the last installed one) and Install.");
        BuildShapes();
        Refresh();
    }

    private void ShowNewLook()
    {
        _look = null;
        _plan = null;
        _filling = true;
        NameBox.Text = "";
        RenameButton.Visibility = Visibility.Collapsed;
        LayoutBox.IsEnabled = true;
        LayoutBox.SelectedIndex = 0;
        _filling = false;
        CurrentButton.IsEnabled = false;
        ClearPainting();
        ShowTemplate();
        BuildShapes();
        Refresh();
    }

    private void ShowTemplate()
    {
        CurrentLabel.Text = "Stock layout";
        CurrentImage.Source = Images.ToBitmap(Dds.DecodeTopLevel(_workspace!.HelmTemplate(SelectedLayout)));
    }

    private void BuildShapes()
    {
        _shapes.Clear();
        ShapesPanel.Children.Clear();
        if (_workspace == null) return;
        if (_look != null && _look.Layout == null)
        {
            ShapesPanel.Children.Add(new TextBlock { Text = "The layout of this look is unknown: no shape can be added.", TextWrapping = TextWrapping.Wrap });
            return;
        }
        var made = _look?.Pieces.Select(p => p.Models).ToHashSet() ?? [];
        foreach (HelmShape shape in _workspace.HelmShapes(SelectedLayout))
        {
            bool isMade = made.Contains(shape.Models);
            var box = new CheckBox
            {
                Content = isMade ? $"{shape.Name} (made)" : shape.Name,
                IsChecked = isMade,
                IsEnabled = !isMade,
                ToolTip = $"Copied from item {shape.StockObjectId}",
            };
            box.Click += (_, _) => Refresh();
            _shapes.Add((shape, box, isMade));
            ShapesPanel.Children.Add(box);
        }
        BuildPreviewShapes();
    }

    // ----- preview (owner 2026-12-14: the chosen shape in 3D wearing the picture being made)

    private readonly AxisAngleRotation3D _turn = new(new Vector3D(0, 0, 1), 0);
    private readonly AxisAngleRotation3D _tilt = new(new Vector3D(1, 0, 0), 0);

    private void BuildPreviewShapes()
    {
        PreviewShapeBox.ItemsSource = _shapes.Select(s => s.Shape.Name).ToArray();
        PreviewShapeBox.SelectedIndex = _shapes.Count > 0 ? 0 : -1;
        ShowPreview();
    }

    private void PreviewShape_Changed(object sender, SelectionChangedEventArgs e) => ShowPreview();

    private void PreviewAngle_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TurnSlider == null || TiltSlider == null) return;
        _turn.Angle = TurnSlider.Value;
        _tilt.Angle = TiltSlider.Value;
    }

    /// <summary>The texture the preview wears: the loaded picture as the game will get it, else the look's texture, else the layout's.</summary>
    private BitmapSource? PreviewTexture()
    {
        if (_workspace == null) return null;
        if (_painting != null)
        {
            var (width, height) = _workspace.HelmGameSize(SelectedLayout);
            return Images.ToBitmap(_painting.Width == width && _painting.Height == height ? _painting : _painting.Resize(width, height));
        }
        return CurrentImage.Source as BitmapSource;
    }

    private void ShowPreview()
    {
        PreviewView.Children.Clear();
        PreviewNote.Text = "";
        if (_workspace == null || PreviewShapeBox.SelectedIndex < 0 || PreviewShapeBox.SelectedIndex >= _shapes.Count) return;
        HelmMesh? mesh;
        try { mesh = _workspace.HelmPreviewMesh(_shapes[PreviewShapeBox.SelectedIndex].Shape); }
        catch (Exception exception) { Log($"Preview: {exception.Message}"); mesh = null; }
        if (mesh == null)
        {
            PreviewNote.Text = "Preview not available for this shape (its model is in a format the studio cannot read).";
            return;
        }
        BitmapSource? texture = PreviewTexture();
        if (texture == null) return;

        float[] p = mesh.Positions;
        double Mid(int axis) { var values = p.Where((_, i) => i % 3 == axis).ToArray(); return (values.Min() + values.Max()) / 2; }
        double cx = Mid(0), cy = Mid(1), cz = Mid(2);
        var geometry = new MeshGeometry3D();
        double radius = 0.1;
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            var point = new Point3D(p[i * 3] - cx, p[i * 3 + 1] - cy, p[i * 3 + 2] - cz);
            radius = Math.Max(radius, ((Vector3D)point).Length);
            geometry.Positions.Add(point);
            geometry.TextureCoordinates.Add(new Point(mesh.TextureCoordinates[i * 2], mesh.TextureCoordinates[i * 2 + 1]));
        }
        foreach (int index in mesh.Triangles) geometry.TriangleIndices.Add(index);
        geometry.Freeze();
        var brush = new ImageBrush(texture)
        {
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 1, 1),
            TileMode = TileMode.Tile,
        };
        brush.Freeze();
        var material = new DiffuseMaterial(brush);
        var model = new GeometryModel3D(geometry, material) { BackMaterial = material };
        var rotation = new Transform3DGroup();
        rotation.Children.Add(new RotateTransform3D(_turn));
        rotation.Children.Add(new RotateTransform3D(_tilt));
        model.Transform = rotation;

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(0x70, 0x70, 0x70)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0xC0, 0xC0, 0xC0), new Vector3D(0.3, 1, -0.4)));
        PreviewView.Camera = new PerspectiveCamera(new Point3D(0, -radius * 3.2, 0), new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), 40);
        PreviewView.Children.Add(new ModelVisual3D { Content = lights });
        PreviewView.Children.Add(new ModelVisual3D { Content = model });
    }

    private IReadOnlyList<HelmShape> NewShapes => _shapes.Where(s => !s.Made && s.Box.IsChecked == true).Select(s => s.Shape).ToArray();

    private void NameOrLayout_Changed(object sender, EventArgs e)
    {
        if (_filling || _workspace == null) return;
        if (_look != null)
        {
            string typed = NameBox.Text.Trim();
            RenameButton.IsEnabled = typed != _look.Name && ArmorCatalog.IsValidName(typed);
            return;
        }
        if (sender == LayoutBox)
        {
            ClearPainting();
            ShowTemplate();
            BuildShapes();
        }
        Refresh();
    }

    /// <summary>The new look's plan, the texture name, and whether Install can run.</summary>
    private void Refresh()
    {
        if (_workspace == null) return;
        var newShapes = NewShapes;
        if (_look == null)
        {
            _plan = null;
            string name = NameBox.Text.Trim();
            string message = "";
            try
            {
                if (name.Length > 0 && newShapes.Count > 0) _plan = HelmCatalog.PlanNewLook(_workspace.Data, name, SelectedLayout, newShapes);
            }
            catch (ArgumentException exception) { message = exception.Message; }
            TextureText.Text = _plan != null ? $"{_plan.Texture}.png" : "(name the look first)";
            InfoText.Text = _plan != null
                ? $"New helm look {_plan.Name} ({SelectedLayout.Name}): items " + string.Join(", ", _plan.Pieces.Select(p => $"{p.ObjectId} \"{p.Name}\"")) +
                  ". One picture for all of them."
                : message.Length > 0 ? message
                : "Name the look (3 to 40 letters, digits, spaces, apostrophes or dashes), choose its layout, tick its shapes and load its picture.";
            InstallButton.IsEnabled = _plan != null && _painting != null;
            InstallButton.Content = $"Install new look ({newShapes.Count} helm(s))";
        }
        else
        {
            TextureText.Text = $"{_look.Texture}.png";
            InfoText.Text = $"Editing {_look.Name} ({_look.Layout?.Name ?? "unknown layout"}): items " +
                            string.Join(", ", _look.Pieces.Select(p => $"{p.ObjectId} \"{p.Name}\"")) +
                            ". Load a new picture and/or tick more shapes. To rename the look, type the new name and press Rename.";
            InstallButton.IsEnabled = _painting != null || newShapes.Count > 0;
            InstallButton.Content = $"Install ({(_painting != null ? "new picture" : "same picture")}, {newShapes.Count} new helm(s))";
        }
    }

    // ----- template and picture

    /// <summary>Owner 2026-12-13: a zip with every stock texture of the layout, one per material, named after it.</summary>
    private void Template_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace == null) return;
        HelmLayout layout = SelectedLayout;
        var dialog = new SaveFileDialog
        {
            Title = "Save the stock layouts (one per material)",
            FileName = $"helm-{layout.Name.ToLowerInvariant()}-templates.zip",
            Filter = "Zip|*.zip",
        };
        if (dialog.ShowDialog(Owner) != true) return;
        try
        {
            var templates = _workspace.HelmTemplates(layout);
            if (File.Exists(dialog.FileName)) File.Delete(dialog.FileName);
            using (ZipArchive zip = ZipFile.Open(dialog.FileName, ZipArchiveMode.Create))
                foreach (var (name, dds) in templates)
                {
                    using Stream stream = zip.CreateEntry(name).Open();
                    Png.Save(Dds.DecodeTopLevel(dds), stream);
                }
            Log($"Saved {templates.Count} stock layouts to {dialog.FileName}");
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void Current_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace == null || _look == null) return;
        var dialog = new SaveFileDialog { Title = "Save the look's current texture", FileName = $"{_look.Texture}.png", Filter = "PNG|*.png" };
        if (dialog.ShowDialog(Owner) != true) return;
        try
        {
            byte[] dds = _workspace.TryOwnerHelmTexture(_look.Texture) ?? throw new FileNotFoundException($"{_look.Texture}.dds is missing from pskin097.mpk.");
            using (Stream stream = File.Create(dialog.FileName)) Png.Save(Dds.DecodeTopLevel(dds), stream);
            Log($"Saved {dialog.FileName}");
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void LoadPng_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "PNG for the helm look", Filter = "PNG|*.png" };
        if (dialog.ShowDialog(Owner) != true || _workspace == null) return;
        try
        {
            byte[] png = File.ReadAllBytes(dialog.FileName);
            RgbImage painting = Png.Load(new MemoryStream(png));
            var (width, height) = _workspace.HelmGameSize(SelectedLayout);
            RgbImage sized = painting.Width == width && painting.Height == height ? painting : painting.Resize(width, height);
            _png = png;
            _painting = painting;
            NewImage.Source = Images.ToBitmap(Dds.DecodeTopLevel(Dds.EncodeDxt1(sized)));
            NoteText.Text = painting.Width == width && painting.Height == height
                ? $"{Path.GetFileName(dialog.FileName)}: {painting.Width}x{painting.Height}, the game's size."
                : $"{Path.GetFileName(dialog.FileName)}: {painting.Width}x{painting.Height}, will be resized to {width}x{height}.";
            ShowPreview();
        }
        catch (Exception exception) { Fail(exception); }
        Refresh();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ClearPainting();
        ShowPreview();
        Refresh();
    }

    private void ClearPainting()
    {
        _png = null;
        _painting = null;
        NewImage.Source = null;
        NoteText.Text = "";
    }

    // ----- install

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace == null) return;
        try
        {
            if (GameProcess.IsRunning()) throw new InvalidOperationException("The game is running on this PC: close it before installing.");
            var newShapes = NewShapes;
            ArmorChange change;
            string name, texture, what;
            if (_look == null)
            {
                if (_plan == null || _painting == null) return;
                change = _workspace.BuildNewHelm(_plan, _painting);
                (name, texture) = (_plan.Name, _plan.Texture);
                what = $"Add the helm look {name} ({_plan.Layout.Name}) with {_plan.Pieces.Count} helm(s).";
            }
            else
            {
                change = _workspace.BuildHelmEdit(_look, _painting, newShapes);
                (name, texture) = (_look.Name, _look.Texture);
                what = $"Change {name}: {(_painting != null ? "new picture" : "same picture")}, {newShapes.Count} new helm(s).";
            }
            byte[]? gamedata = change.Files.FirstOrDefault(f => f.RelativePath == ArmorWorkspace.GameDataPath).Bytes;
            GameData data = gamedata != null ? new GameData(Mpk.Read(gamedata)) : _workspace.Data;
            var installer = new ArmorInstaller(_client);
            var paintings = _png != null ? new[] { ($"{texture}.png", _png) } : [];
            string summary = what + "\n\nFiles written:\n" +
                             string.Join("\n", change.Files.Select(f => $"  app\\{f.RelativePath.Replace('/', '\\')}")) + "\n" +
                             string.Join("\n", paintings.Select(p => $"  tools\\skins\\{p.Item1}")) +
                             $"\n  {ArmorInstaller.SyncList}\n  tools\\CHECKSUMS.txt\n  {installer.LooksPath}\n\n" +
                             "A backup of every replaced file is made first. Install?";
            if (MessageBox.Show(Owner!, summary, "Armor Set Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (ReadAgainIfChanged()) return;

            string backup = installer.Install(new InstallRequest($"helm-{name}", change.Files, paintings, OwnerLooks.Generate(data)));
            Log($"Backup: {backup}");
            Verify(name, _painting != null);
            Log($"Installed {name}. The Bounty Reskin Master offers its helms at the next hand-over; the LAN PCs get the files with the client update.");
            Reload(name);
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace == null || _look == null) return;
        string oldName = _look.Name, newName = NameBox.Text.Trim();
        try
        {
            if (GameProcess.IsRunning()) throw new InvalidOperationException("The game is running on this PC: close it before renaming.");
            ArmorChange change = _workspace.BuildHelmRename(_look, newName);
            GameData data = new(Mpk.Read(change.Files.Single().Bytes));
            var installer = new ArmorInstaller(_client);
            string summary = $"Rename {oldName} to {newName}?\n\nItems: " +
                             string.Join(", ", _look.Pieces.Select(p => $"{p.ObjectId} \"{data.Objects.Rows[p.ObjectId][1]}\"")) +
                             $"\n\nFiles written:\n  app\\{ArmorWorkspace.GameDataPath}\n  {ArmorInstaller.SyncList}\n  tools\\CHECKSUMS.txt\n  {installer.LooksPath}\n\n" +
                             "Ids and texture do not change. A backup of every replaced file is made first.";
            if (MessageBox.Show(Owner!, summary, "Armor Set Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (ReadAgainIfChanged()) return;

            string backup = installer.Install(new InstallRequest($"rename-helm-{oldName}", change.Files, [], OwnerLooks.Generate(data)));
            Log($"Backup: {backup}");
            Verify(newName, false);
            if (new ArmorWorkspace(AppFolder).OwnerHelms().Any(l => l.Name == oldName))
                throw new InvalidDataException($"{oldName} is still in the new gamedata.mpk.");
            Log($"Renamed {oldName} to {newName}.");
            Reload(newName);
        }
        catch (Exception exception) { Fail(exception); }
    }

    /// <summary>Owner 2026-12-12: nothing is written from an old read (see MainWindow.ReadAgainIfChanged).</summary>
    private bool ReadAgainIfChanged()
    {
        var changed = _workspace!.ChangedOnDisk();
        if (changed.Count == 0) return false;
        string files = string.Join(", ", changed.Select(path => $"app\\{path.Replace('/', '\\')}"));
        Log($"Not installed: {files} changed since the studio read them. Read again.");
        MessageBox.Show(Owner!, $"{files} changed since Armor Set Studio read them (another install, a restore or a client update).\n\n" +
                              "Nothing was written. The files are read again: make the change again.", "Armor Set Studio",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        Reload(_look?.Name);
        return true;
    }

    /// <summary>Reads the written files back: the look and its helms are there, its texture is in the sorted archive, the reskin file lists them.</summary>
    private void Verify(string name, bool texture)
    {
        var check = new ArmorWorkspace(AppFolder);
        HelmLook look = check.OwnerHelms().SingleOrDefault(l => l.Name == name) ?? throw new InvalidDataException($"{name} is not in the new gamedata.mpk.");
        if (look.Pieces.Count == 0) throw new InvalidDataException($"{name} has no helm.");
        if (texture && check.TryOwnerHelmTexture(look.Texture) == null) throw new InvalidDataException($"{look.Texture}.dds is not in pskin097.mpk.");
        if (!Mpk.Read(File.ReadAllBytes(Path.Combine(AppFolder, ArmorWorkspace.OwnerHelmArchivePath))).IsSortedAndUnique())
            throw new InvalidDataException("pskin097.mpk is not sorted.");
        string looks = File.ReadAllText(new ArmorInstaller(_client).LooksPath);
        if (look.Pieces.Any(p => !looks.Contains($"{p.ObjectId};")))
            throw new InvalidDataException("The reskin file does not list every helm of the look.");
        Log($"Verified: {name} has {look.Pieces.Count} helm(s), items {look.Pieces.Min(p => p.ObjectId)}-{look.Pieces.Max(p => p.ObjectId)}.");
    }
}
