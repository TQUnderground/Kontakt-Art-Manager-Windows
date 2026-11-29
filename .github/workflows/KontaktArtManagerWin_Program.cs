using System.Drawing;
using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace KontaktArtManager;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public sealed record LibraryEntry(
    string Name,
    string FolderPath,
    string VendorFolder,
    bool HasLocalImage,
    string? LocalImagePath,
    bool HasNiResources
);

public sealed record WebImageResult(
    string Title,
    string ImageUrl,
    int Width,
    int Height
);

public sealed record AlteredLogEntry(
    DateTime Timestamp,
    string LibraryName,
    string Action,
    string Detail
);

public sealed class MainForm : Form
{
    private const string NiResourcesRoot = @"C:\Users\Public\Documents\NI Resources\image";
    private const int TileWidth = 500;
    private const int TileHeight = 260;
    private const int PluginWidth = 268;
    private const int PluginHeight = 132;
    private const int BannerWidth = 1280;
    private const int BannerHeight = 152;

    private static readonly string[] SkippedFolderNames =
    [
        "samples", "sample", "multis", "instruments", "documentation",
        "presets", "snapshots", "resources", "wallpaper", "wallpapers",
        "_backups", ".git", ".vs", "bin", "obj"
    ];

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Button _selectFolderBtn = new() { Text = "Select Libraries Folder...", Width = 180, Height = 30 };
    private readonly ComboBox _filterCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly Button _exportCsvBtn = new() { Text = "Export CSV", Width = 95, Height = 30 };
    private readonly Button _dayNightBtn = new() { Text = "Night Mode", Width = 95, Height = 30 };
    private readonly Button _aboutBtn = new() { Text = "About", Width = 70, Height = 30 };
    private readonly Button _helpBtn = new() { Text = "Help", Width = 70, Height = 30 };
    private readonly Button _backToWorkBtn = new() { Text = "Back to Work View", Width = 135, Height = 30, Visible = false };

    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
    };

    private readonly Panel _workPanel = new() { Dock = DockStyle.Fill };
    private readonly RichTextBox _infoBox = new() { Dock = DockStyle.Fill, ReadOnly = true, Visible = false, Font = new Font("Segoe UI", 10.5f) };

    private readonly Label _selectedLibraryLabel = new() { Text = "No library selected", Font = new Font("Segoe UI", 13f, FontStyle.Bold), AutoSize = true };
    private readonly TextBox _searchBox = new() { PlaceholderText = "Search web for library artwork...", Width = 240 };
    private readonly ComboBox _sizeFilterCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 95 };
    private readonly Button _searchBtn = new() { Text = "Search", Width = 75 };
    private readonly Button _prevBtn = new() { Text = "<", Width = 36 };
    private readonly Button _nextBtn = new() { Text = ">", Width = 36 };
    private readonly Button _searchMoreBtn = new() { Text = "Search More", Width = 95 };
    private readonly Button _resetSearchBtn = new() { Text = "Reset", Width = 65 };
    private readonly Button _pickFileBtn = new() { Text = "Pick Image...", Width = 95 };
    private readonly Button _copyUrlBtn = new() { Text = "Copy URL", Width = 80 };

    private readonly CheckBox _hiResScaleCheck = new() { Text = "HiRes Scale", AutoSize = true };
    private readonly TextBox _overlayTextBox = new() { PlaceholderText = "Add Library Title to Picture", Width = 210 };
    private readonly NumericUpDown _fontSizeBox = new() { Minimum = 12, Maximum = 140, Value = 34, Width = 60 };
    private readonly ComboBox _applyToCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 95 };
    private readonly Button _finaliseBtn = new() { Text = "Finalise", Width = 85 };
    private readonly Button _revertBtn = new() { Text = "Revert to Original", Width = 125 };

    private readonly Button _saveThumbBtn = new() { Text = "Save Thumbnail Only", Width = 145, Height = 32, BackColor = System.Drawing.Color.SteelBlue, ForeColor = System.Drawing.Color.White, FlatStyle = FlatStyle.Flat };
    private readonly Button _saveBannerBtn = new() { Text = "Save Banner Only", Width = 135, Height = 32, BackColor = System.Drawing.Color.SeaGreen, ForeColor = System.Drawing.Color.White, FlatStyle = FlatStyle.Flat };
    private readonly Button _saveBothBtn = new() { Text = "Save Both to Library", Width = 145, Height = 32, BackColor = System.Drawing.Color.Firebrick, ForeColor = System.Drawing.Color.White, FlatStyle = FlatStyle.Flat };

    private readonly Button _batchExistingBtn = new() { Text = "Batch: Use Existing Art", Width = 155 };
    private readonly Button _batchStagedBtn = new() { Text = "Batch: Apply Staged Art", Width = 155 };
    private readonly Button _restoreBackupBtn = new() { Text = "Restore Backup", Width = 115 };
    private readonly Button _showLogBtn = new() { Text = "Altered Log", Width = 95 };

    private readonly PictureBox _previewBox = new()
    {
        Width = 420,
        Height = 200,
        SizeMode = PictureBoxSizeMode.Zoom,
        BorderStyle = BorderStyle.FixedSingle,
        AllowDrop = true
    };

    private readonly Label _statusLabel = new() { Text = "Ready. Select a Kontakt libraries folder to begin.", Dock = DockStyle.Bottom, Height = 24 };

    private List<LibraryEntry> _allLibraries = [];
    private List<LibraryEntry> _filteredLibraries = [];
    private List<WebImageResult> _searchResults = [];
    private int _searchIndex = -1;
    private string? _currentSourceUrlOrPath;
    private SixLabors.ImageSharp.Image<Rgba32>? _sourceImage;
    private SixLabors.ImageSharp.Image<Rgba32>? _finalisedImage;
    private bool _isFinalised;
    private bool _darkMode;
    private readonly List<AlteredLogEntry> _alteredLog = [];

    public MainForm()
    {
        Text = "Kontakt Art Manager v40 (Windows)";
        Size = new Size(1180, 760);
        MinimumSize = new Size(980, 640);

        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) KontaktArtManager/40.0");

        BuildUi();
        WireEvents();
        ApplyTheme();
    }

    private void BuildUi()
    {
        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(8, 6, 8, 4),
            AutoScroll = true
        };

        _filterCombo.Items.AddRange(["All", "Local", "New", "OK"]);
        _filterCombo.SelectedIndex = 0;

        _sizeFilterCombo.Items.AddRange(["All", "Medium", "Large"]);
        _sizeFilterCombo.SelectedIndex = 0;

        _applyToCombo.Items.AddRange(["All", "Tile", "Banner"]);
        _applyToCombo.SelectedIndex = 0;

        topBar.Controls.AddRange([
            _selectFolderBtn,
            new Label { Text = "Filter:", AutoSize = true, Padding = new Padding(6, 7, 0, 0) },
            _filterCombo,
            _exportCsvBtn,
            _dayNightBtn,
            _aboutBtn,
            _helpBtn,
            _backToWorkBtn
        ]);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            SplitterDistance = 390
        };

        var leftPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Batch", HeaderText = "Batch", Width = 55, FillWeight = 18 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Library", HeaderText = "Library", ReadOnly = true, FillWeight = 45 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", ReadOnly = true, FillWeight = 22 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Vendor", HeaderText = "Vendor", ReadOnly = true, FillWeight = 30 });
        leftPanel.Controls.Add(_grid);

        var batchBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38 };
        batchBar.Controls.AddRange([_batchExistingBtn, _batchStagedBtn, _restoreBackupBtn, _showLogBtn]);
        leftPanel.Controls.Add(batchBar);

        var rightLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            ColumnCount = 1,
            RowCount = 6
        };
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var searchRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, AutoSize = true };
        searchRow.Controls.AddRange([_searchBox, _sizeFilterCombo, _searchBtn, _prevBtn, _nextBtn, _searchMoreBtn, _resetSearchBtn]);

        var sourceRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, AutoSize = true };
        sourceRow.Controls.AddRange([_pickFileBtn, _copyUrlBtn, _hiResScaleCheck]);

        var overlayRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, AutoSize = true };
        overlayRow.Controls.AddRange([
            _overlayTextBox,
            new Label { Text = "pt:", AutoSize = true, Padding = new Padding(2, 7, 0, 0) },
            _fontSizeBox,
            new Label { Text = "Apply to:", AutoSize = true, Padding = new Padding(4, 7, 0, 0) },
            _applyToCombo,
            _finaliseBtn,
            _revertBtn
        ]);

        var saveRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, AutoSize = true };
        saveRow.Controls.AddRange([_saveThumbBtn, _saveBannerBtn, _saveBothBtn]);

        rightLayout.Controls.Add(_selectedLibraryLabel, 0, 0);
        rightLayout.Controls.Add(searchRow, 0, 1);
        rightLayout.Controls.Add(sourceRow, 0, 2);
        rightLayout.Controls.Add(overlayRow, 0, 3);
        rightLayout.Controls.Add(_previewBox, 0, 4);
        rightLayout.Controls.Add(saveRow, 0, 5);

        split.Panel1.Controls.Add(leftPanel);
        split.Panel2.Controls.Add(rightLayout);
        _workPanel.Controls.Add(split);

        Controls.Add(_workPanel);
        Controls.Add(_infoBox);
        Controls.Add(topBar);
        Controls.Add(_statusLabel);
    }

    private void WireEvents()
    {
        _selectFolderBtn.Click += (_, _) => SelectLibrariesFolder();
        _filterCombo.SelectedIndexChanged += (_, _) => ApplyLibraryFilter();
        _grid.SelectionChanged += (_, _) => OnLibrarySelected();
        _exportCsvBtn.Click += (_, _) => ExportVendorCsv();

        _dayNightBtn.Click += (_, _) =>
        {
            _darkMode = !_darkMode;
            _dayNightBtn.Text = _darkMode ? "Day Mode" : "Night Mode";
            ApplyTheme();
        };

        _aboutBtn.Click += (_, _) => ShowInfoView(BuildAboutText());
        _helpBtn.Click += (_, _) => ShowInfoView(BuildHelpText());
        _backToWorkBtn.Click += (_, _) => HideInfoView();

        _searchBtn.Click += async (_, _) => await SearchWebImagesAsync(append: false);
        _searchMoreBtn.Click += async (_, _) => await SearchWebImagesAsync(append: true);
        _prevBtn.Click += (_, _) => StepSearchResult(-1);
        _nextBtn.Click += (_, _) => StepSearchResult(1);
        _resetSearchBtn.Click += (_, _) => ResetSearch();

        _pickFileBtn.Click += (_, _) => PickLocalImage();
        _copyUrlBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_currentSourceUrlOrPath))
            {
                Clipboard.SetText(_currentSourceUrlOrPath);
                SetStatus("Copied source path/URL to clipboard.");
            }
        };

        _hiResScaleCheck.CheckedChanged += (_, _) => RefreshPreview();
        _finaliseBtn.Click += (_, _) => FinaliseArtwork();
        _revertBtn.Click += (_, _) => RevertArtwork();

        _saveThumbBtn.Click += (_, _) => SaveCurrentSelection(saveThumb: true, saveBanner: false);
        _saveBannerBtn.Click += (_, _) => SaveCurrentSelection(saveThumb: false, saveBanner: true);
        _saveBothBtn.Click += (_, _) => SaveCurrentSelection(saveThumb: true, saveBanner: true);

        _batchExistingBtn.Click += (_, _) => RunBatchExistingArt();
        _batchStagedBtn.Click += (_, _) => RunBatchStagedArt();
        _restoreBackupBtn.Click += (_, _) => RestoreLatestBackup();
        _showLogBtn.Click += (_, _) => ShowAlteredLog();

        _previewBox.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
                e.Effect = DragDropEffects.Copy;
        };
        _previewBox.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                LoadImageFromFile(files[0]);
        };
    }

    private void SelectLibrariesFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Select your Kontakt libraries root folder" };
        if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath))
            return;

        ScanLibraries(dialog.SelectedPath);
    }

    private void ScanLibraries(string rootPath)
    {
        _allLibraries.Clear();
        var niImageRoot = NiResourcesRoot;

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(rootPath, "*", SearchOption.AllDirectories))
            {
                var folderName = Path.GetFileName(dir);
                if (SkippedFolderNames.Contains(folderName, StringComparer.OrdinalIgnoreCase))
                    continue;

                bool hasNicntOrNki = Directory.EnumerateFiles(dir, "*.nicnt", SearchOption.TopDirectoryOnly).Any()
                    || Directory.EnumerateFiles(dir, "*.nki", SearchOption.TopDirectoryOnly).Any();

                if (!hasNicntOrNki)
                    continue;

                var localArt = Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                                      || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                                      || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase));

                var parentDir = Directory.GetParent(dir)?.FullName ?? rootPath;
                var vendorFolder = Path.GetFileName(parentDir);
                var niTargetDir = Path.Combine(niImageRoot, folderName);
                bool hasNi = Directory.Exists(niTargetDir)
                    && File.Exists(Path.Combine(niTargetDir, "MST_artwork.png"));

                _allLibraries.Add(new LibraryEntry(folderName, dir, vendorFolder, localArt != null, localArt, hasNi));
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Error scanning folder: {ex.Message}", "Scan Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        _allLibraries = _allLibraries
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        ApplyLibraryFilter();
        SetStatus($"Scanned {_allLibraries.Count} Kontakt libraries.");
    }

    private void ApplyLibraryFilter()
    {
        var filter = _filterCombo.SelectedItem?.ToString() ?? "All";
        _filteredLibraries = filter switch
        {
            "Local" => _allLibraries.Where(l => l.HasLocalImage).ToList(),
            "New" => _allLibraries.Where(l => !l.HasLocalImage && !l.HasNiResources).ToList(),
            "OK" => _allLibraries.Where(l => l.HasNiResources).ToList(),
            _ => _allLibraries.ToList()
        };

        _grid.Rows.Clear();
        foreach (var lib in _filteredLibraries)
        {
            var status = lib.HasNiResources ? "[OK]" : (lib.HasLocalImage ? "[Local]" : "[New]");
            _grid.Rows.Add(false, lib.Name, status, lib.VendorFolder);
        }

        if (_filteredLibraries.Count > 0 && _grid.Rows.Count > 0)
        {
            _grid.Rows[0].Selected = true;
            OnLibrarySelected();
        }
    }

    private LibraryEntry? GetSelectedLibrary()
    {
        if (_grid.CurrentRow == null || _grid.CurrentRow.Index < 0 || _grid.CurrentRow.Index >= _filteredLibraries.Count)
            return null;
        return _filteredLibraries[_grid.CurrentRow.Index];
    }

    private void OnLibrarySelected()
    {
        var lib = GetSelectedLibrary();
        if (lib == null) return;

        _selectedLibraryLabel.Text = lib.Name;
        _searchBox.Text = lib.Name;
        _overlayTextBox.Text = lib.Name;
        _isFinalised = false;
        _finalisedImage?.Dispose();
        _finalisedImage = null;

        if (lib.HasLocalImage && lib.LocalImagePath != null)
        {
            LoadImageFromFile(lib.LocalImagePath);
        }
        else
        {
            var niArt = Path.Combine(NiResourcesRoot, lib.Name, "MST_artwork.png");
            if (File.Exists(niArt))
                LoadImageFromFile(niArt);
        }
    }

    private void PickLocalImage()
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
            LoadImageFromFile(ofd.FileName);
    }

    private void LoadImageFromFile(string path)
    {
        try
        {
            var loaded = SixLabors.ImageSharp.Image.Load<Rgba32>(path);
            _sourceImage?.Dispose();
            _sourceImage = loaded;
            _currentSourceUrlOrPath = path;
            _isFinalised = false;
            _finalisedImage?.Dispose();
            _finalisedImage = null;
            RefreshPreview();
            SetStatus($"Loaded image: {Path.GetFileName(path)} ({loaded.Width}x{loaded.Height})");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not load image: {ex.Message}", "Image Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task SearchWebImagesAsync(bool append)
    {
        var query = _searchBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(query)) return;

        SetStatus($"Searching web for \"{query}\"...");
        try
        {
            var encoded = Uri.EscapeDataString(query);
            var url = $"https://duckduckgo.com/?q={encoded}&iax=images&ia=images";
            var html = await _http.GetStringAsync(url);

            var vqdToken = ExtractVqd(html);
            if (string.IsNullOrEmpty(vqdToken))
            {
                SetStatus("No search token returned; try Pick Image or drag-and-drop.");
                return;
            }

            var jsonUrl = $"https://duckduckgo.com/i.js?l=us-en&o=json&q={encoded}&vqd={Uri.EscapeDataString(vqdToken)}&f=,,,,,&p=1";
            var payload = await _http.GetFromJsonAsync<DdgImageResponse>(jsonUrl);
            var results = payload?.Results ?? [];

            var sizeFilter = _sizeFilterCombo.SelectedItem?.ToString() ?? "All";
            var filtered = results
                .Where(r => !string.IsNullOrWhiteSpace(r.Image))
                .Where(r => sizeFilter switch
                {
                    "Large" => r.Width >= 1000 && r.Height >= 500,
                    "Medium" => r.Width >= 500 && r.Height >= 260,
                    _ => true
                })
                .Select(r => new WebImageResult(r.Title ?? query, r.Image!, r.Width, r.Height))
                .ToList();

            if (!append)
            {
                _searchResults = filtered;
                _searchIndex = _searchResults.Count > 0 ? 0 : -1;
            }
            else
            {
                var existing = new HashSet<string>(_searchResults.Select(x => x.ImageUrl));
                foreach (var item in filtered)
                {
                    if (existing.Add(item.ImageUrl))
                        _searchResults.Add(item);
                }
                if (_searchIndex < 0 && _searchResults.Count > 0)
                    _searchIndex = 0;
            }

            if (_searchIndex >= 0)
                await LoadSearchResultAtIndexAsync(_searchIndex);
            else
                SetStatus("No matching web images found.");
        }
        catch (Exception ex)
        {
            SetStatus($"Web search error: {ex.Message}");
        }
    }

    private static string? ExtractVqd(string html)
    {
        const string marker = "vqd='";
        var idx = html.IndexOf(marker, StringComparison.Ordinal);
        if (idx >= 0)
        {
            var start = idx + marker.Length;
            var end = html.IndexOf('\'', start);
            if (end > start) return html[start..end];
        }
        const string marker2 = "vqd=\"";
        idx = html.IndexOf(marker2, StringComparison.Ordinal);
        if (idx >= 0)
        {
            var start = idx + marker2.Length;
            var end = html.IndexOf('"', start);
            if (end > start) return html[start..end];
        }
        return null;
    }

    private void StepSearchResult(int delta)
    {
        if (_searchResults.Count == 0) return;
        _searchIndex = (_searchIndex + delta + _searchResults.Count) % _searchResults.Count;
        _ = LoadSearchResultAtIndexAsync(_searchIndex);
    }

    private async Task LoadSearchResultAtIndexAsync(int idx)
    {
        if (idx < 0 || idx >= _searchResults.Count) return;
        var item = _searchResults[idx];
        try
        {
            var bytes = await _http.GetByteArrayAsync(item.ImageUrl);
            using var ms = new MemoryStream(bytes);
            var img = SixLabors.ImageSharp.Image.Load<Rgba32>(ms);
            _sourceImage?.Dispose();
            _sourceImage = img;
            _currentSourceUrlOrPath = item.ImageUrl;
            _isFinalised = false;
            _finalisedImage?.Dispose();
            _finalisedImage = null;
            RefreshPreview();
            SetStatus($"Result {idx + 1}/{_searchResults.Count}: {img.Width}x{img.Height}");
        }
        catch
        {
            SetStatus($"Failed to fetch image {idx + 1}; try Next.");
        }
    }

    private void ResetSearch()
    {
        _searchResults.Clear();
        _searchIndex = -1;
        _currentSourceUrlOrPath = null;
        SetStatus("Web search reset.");
    }

    private void FinaliseArtwork()
    {
        if (_sourceImage == null)
        {
            MessageBox.Show(this, "Load or search an image first.", "Nothing to Finalise", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _finalisedImage?.Dispose();
        _finalisedImage = BuildProcessedImage(_sourceImage, TileWidth * 2, TileHeight * 2, _hiResScaleCheck.Checked, _overlayTextBox.Text, (float)_fontSizeBox.Value);
        _isFinalised = true;
        RefreshPreview();
        SetStatus("Artwork finalised. Ready to save.");
    }

    private void RevertArtwork()
    {
        _overlayTextBox.Clear();
        _isFinalised = false;
        _finalisedImage?.Dispose();
        _finalisedImage = null;
        RefreshPreview();
        SetStatus("Reverted to original image.");
    }

    private static SixLabors.ImageSharp.Image<Rgba32> BuildProcessedImage(
        SixLabors.ImageSharp.Image<Rgba32> source,
        int targetW,
        int targetH,
        bool hiResScale,
        string overlayText,
        float fontSizePt)
    {
        var clone = source.Clone(ctx =>
        {
            var sampler = hiResScale ? KnownResamplers.Lanczos3 : KnownResamplers.Bicubic;
            ctx.Resize(new ResizeOptions
            {
                Size = new SixLabors.ImageSharp.Size(targetW, targetH),
                Mode = ResizeMode.Crop,
                Sampler = sampler
            });
            if (hiResScale)
            {
                ctx.GaussianSharpen(0.8f);
            }
        });

        if (!string.IsNullOrWhiteSpace(overlayText))
        {
            using var gdiBitmap = new Bitmap(targetW, targetH);
            using (var ms = new MemoryStream())
            {
                clone.Save(ms, new PngEncoder());
                ms.Position = 0;
                using var tempBmp = new Bitmap(ms);
                using var g = Graphics.FromImage(gdiBitmap);
                g.DrawImage(tempBmp, 0, 0, targetW, targetH);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                using var font = new Font("Segoe UI", fontSizePt, FontStyle.Bold, GraphicsUnit.Point);
                var textSize = g.MeasureString(overlayText, font);
                float x = Math.Max(16f, (targetW - textSize.Width) / 2f);
                float y = Math.Max(12f, targetH - textSize.Height - 20f);

                using var shadowBrush = new SolidBrush(System.Drawing.Color.FromArgb(190, 0, 0, 0));
                g.DrawString(overlayText, font, shadowBrush, x + 2f, y + 2f);

                using var textBrush = new SolidBrush(System.Drawing.Color.White);
                g.DrawString(overlayText, font, textBrush, x, y);
            }

            using var outMs = new MemoryStream();
            gdiBitmap.Save(outMs, System.Drawing.Imaging.ImageFormat.Png);
            outMs.Position = 0;
            clone.Dispose();
            return SixLabors.ImageSharp.Image.Load<Rgba32>(outMs);
        }

        return clone;
    }

    private void RefreshPreview()
    {
        var active = _isFinalised && _finalisedImage != null ? _finalisedImage : _sourceImage;
        if (active == null)
        {
            _previewBox.Image = null;
            return;
        }

        using var preview = BuildProcessedImage(
            active,
            TileWidth,
            TileHeight,
            _hiResScaleCheck.Checked,
            _isFinalised ? string.Empty : _overlayTextBox.Text,
            (float)_fontSizeBox.Value);

        using var ms = new MemoryStream();
        preview.Save(ms, new PngEncoder());
        ms.Position = 0;
        var old = _previewBox.Image;
        _previewBox.Image = System.Drawing.Image.FromStream(ms);
        old?.Dispose();
    }

    private void SaveCurrentSelection(bool saveThumb, bool saveBanner)
    {
        var lib = GetSelectedLibrary();
        if (lib == null)
        {
            MessageBox.Show(this, "Select a library first.", "No Library Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var baseImg = _isFinalised && _finalisedImage != null ? _finalisedImage : _sourceImage;
        if (baseImg == null)
        {
            MessageBox.Show(this, "Load or search an image before saving.", "No Image", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!string.IsNullOrWhiteSpace(_overlayTextBox.Text) && !_isFinalised)
        {
            MessageBox.Show(this, "Click Finalise first so your text overlay is locked in before saving.", "Finalise Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SaveLibraryArtwork(lib, baseImg, saveThumb, saveBanner);
    }

    private void SaveLibraryArtwork(LibraryEntry lib, SixLabors.ImageSharp.Image<Rgba32> baseImg, bool saveThumb, bool saveBanner)
    {
        var targetDir = Path.Combine(NiResourcesRoot, lib.Name);
        Directory.CreateDirectory(targetDir);

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        var backupDir = Path.Combine(targetDir, "_backups", stamp);

        var filesToWrite = new List<(string FileName, int W, int H)>();
        if (saveThumb)
        {
            filesToWrite.Add(("MST_artwork.png", TileWidth, TileHeight));
            filesToWrite.Add(("MST_plugin.png", PluginWidth, PluginHeight));
        }
        if (saveBanner)
        {
            filesToWrite.Add(("NKS2_hardware_banner.png", BannerWidth, BannerHeight));
        }

        bool backedUpAny = false;
        foreach (var (fileName, _, _) in filesToWrite)
        {
            var existing = Path.Combine(targetDir, fileName);
            if (File.Exists(existing))
            {
                if (!backedUpAny)
                {
                    Directory.CreateDirectory(backupDir);
                    backedUpAny = true;
                }
                File.Copy(existing, Path.Combine(backupDir, fileName), overwrite: true);
            }
        }

        foreach (var (fileName, w, h) in filesToWrite)
        {
            using var outImg = BuildProcessedImage(baseImg, w, h, _hiResScaleCheck.Checked, string.Empty, 34f);
            outImg.SaveAsPng(Path.Combine(targetDir, fileName));
        }

        _alteredLog.Add(new AlteredLogEntry(DateTime.Now, lib.Name, "Save", string.Join(", ", filesToWrite.Select(f => f.FileName))));
        SetStatus($"Saved artwork for \"{lib.Name}\" to {targetDir}");
    }

    private void RunBatchExistingArt()
    {
        var ticked = GetTickedLibraries().Where(l => l.HasLocalImage && l.LocalImagePath != null).ToList();
        if (ticked.Count == 0)
        {
            MessageBox.Show(this, "No ticked libraries with local images found.", "Batch Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        foreach (var lib in ticked)
        {
            using var img = SixLabors.ImageSharp.Image.Load<Rgba32>(lib.LocalImagePath!);
            SaveLibraryArtwork(lib, img, saveThumb: true, saveBanner: true);
        }

        MessageBox.Show(this, $"Applied existing art to {ticked.Count} libraries.", "Batch Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void RunBatchStagedArt()
    {
        var active = _isFinalised && _finalisedImage != null ? _finalisedImage : _sourceImage;
        if (active == null)
        {
            MessageBox.Show(this, "Stage an image first before running batch apply.", "Batch Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var ticked = GetTickedLibraries();
        if (ticked.Count == 0)
        {
            MessageBox.Show(this, "Tick at least one library in the Batch column.", "Batch Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        foreach (var lib in ticked)
        {
            SaveLibraryArtwork(lib, active, saveThumb: true, saveBanner: true);
        }

        MessageBox.Show(this, $"Applied staged artwork to {ticked.Count} libraries.", "Batch Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private List<LibraryEntry> GetTickedLibraries()
    {
        var list = new List<LibraryEntry>();
        for (int i = 0; i < _grid.Rows.Count && i < _filteredLibraries.Count; i++)
        {
            if (_grid.Rows[i].Cells["Batch"].Value is true)
                list.Add(_filteredLibraries[i]);
        }
        return list;
    }

    private void RestoreLatestBackup()
    {
        var lib = GetSelectedLibrary();
        if (lib == null) return;

        var backupRoot = Path.Combine(NiResourcesRoot, lib.Name, "_backups");
        if (!Directory.Exists(backupRoot))
        {
            MessageBox.Show(this, "No _backups folder found for this library.", "Restore Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var latest = Directory.GetDirectories(backupRoot)
            .OrderByDescending(d => d, StringComparer.Ordinal)
            .FirstOrDefault();

        if (latest == null)
        {
            MessageBox.Show(this, "No backup snapshots found.", "Restore Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var targetDir = Path.Combine(NiResourcesRoot, lib.Name);
        foreach (var file in Directory.GetFiles(latest))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }

        _alteredLog.Add(new AlteredLogEntry(DateTime.Now, lib.Name, "Restore Backup", Path.GetFileName(latest)));
        SetStatus($"Restored backup {Path.GetFileName(latest)} for \"{lib.Name}\".");
    }

    private void ShowAlteredLog()
    {
        if (_alteredLog.Count == 0)
        {
            MessageBox.Show(this, "No changes recorded in this session yet.", "Altered Log", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var sb = new StringBuilder();
        foreach (var entry in _alteredLog)
        {
            sb.AppendLine($"{entry.Timestamp:yyyy-MM-dd HH:mm:ss} | {entry.LibraryName} | {entry.Action} | {entry.Detail}");
        }

        Clipboard.SetText(sb.ToString());
        ShowInfoView("ALTERED LOG (COPIED TO CLIPBOARD)\n==================================\n\n" + sb);
    }

    private void ExportVendorCsv()
    {
        if (_allLibraries.Count == 0) return;

        using var sfd = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "kontakt_libraries_vendors.csv" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var sb = new StringBuilder();
        sb.AppendLine("Library,VendorFolder,HasLocalImage,HasNiResources,FolderPath");
        foreach (var l in _allLibraries)
        {
            sb.AppendLine($"\"{EscapeCsv(l.Name)}\",\"{EscapeCsv(l.VendorFolder)}\",{l.HasLocalImage},{l.HasNiResources},\"{EscapeCsv(l.FolderPath)}\"");
        }

        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
        SetStatus($"Exported CSV to {sfd.FileName}");
    }

    private static string EscapeCsv(string s) => s.Replace("\"", "\"\"");

    private void ShowInfoView(string text)
    {
        _infoBox.Text = text;
        _infoBox.Visible = true;
        _workPanel.Visible = false;
        _backToWorkBtn.Visible = true;
    }

    private void HideInfoView()
    {
        _infoBox.Visible = false;
        _workPanel.Visible = true;
        _backToWorkBtn.Visible = false;
    }

    private void ApplyTheme()
    {
        var back = _darkMode ? System.Drawing.Color.FromArgb(30, 32, 36) : System.Drawing.SystemColors.Control;
        var fore = _darkMode ? System.Drawing.Color.Gainsboro : System.Drawing.SystemColors.ControlText;
        var gridBack = _darkMode ? System.Drawing.Color.FromArgb(42, 45, 50) : System.Drawing.SystemColors.Window;

        BackColor = back;
        ForeColor = fore;
        _infoBox.BackColor = gridBack;
        _infoBox.ForeColor = fore;
        _grid.BackgroundColor = gridBack;
        _grid.DefaultCellStyle.BackColor = gridBack;
        _grid.DefaultCellStyle.ForeColor = fore;
    }

    private void SetStatus(string message) => _statusLabel.Text = message;

    private static string BuildAboutText() =>
        "KONTAKT ART MANAGER v40 (WINDOWS)\n" +
        "================================\n\n" +
        "Copyright 2026, Thorsten Quandt and Gemini | v40\n\n" +
        "Independent utility for managing Native Instruments Kontakt 8 artwork under:\n" +
        @"C:\Users\Public\Documents\NI Resources\image\<Library Name>\" + "\n\n" +
        "Not affiliated with, sponsored by, or endorsed by Native Instruments GmbH or DuckDuckGo.";

    private static string BuildHelpText() =>
        "QUICK START (WINDOWS / KONTAKT 8)\n" +
        "---------------------------------\n" +
        "1. Click Select Libraries Folder... to scan Kontakt libraries (skipping sample folders).\n" +
        "2. Search the web for pictures (or click Pick Image / drag-and-drop onto the preview), stepping through results with <, >, or Search More.\n" +
        "3. Enter overlay text if desired, pick Tile, Banner, or All, and click Finalise.\n" +
        "4. Click Save Thumbnail Only, Save Banner Only, or Save Both to Library.\n\n" +
        "Output files are written to C:\\Users\\Public\\Documents\\NI Resources\\image\\<Library Name>\\ with automatic _backups snapshots.";

    private sealed class DdgImageResponse
    {
        [JsonPropertyName("results")]
        public List<DdgImageItem>? Results { get; set; }
    }

    private sealed class DdgImageItem
    {
        [JsonPropertyName("image")]
        public string? Image { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("width")]
        public int Width { get; set; }

        [JsonPropertyName("height")]
        public int Height { get; set; }
    }
}
