using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using DtsDvdMuxer.Core;

namespace DtsDvdMuxer.Ui
{
    /// <summary>
    /// Single-screen WinForms UI streamlining AudioMuxer's multi-window SurCode DTS -> DVD NTSC ISO workflow.
    /// </summary>
    public sealed class MainForm : Form
    {
        private TextBox _txtCoverPath;
        private Button _btnBrowseCover;
        private Button _btnClearCover;
        private PictureBox _picPreview;
        private Label _lblPreviewCaption;

        private TextBox _txtArtist;
        private TextBox _txtAlbum;
        private TextBox _txtOutDir;
        private Button _btnBrowseOutDir;
        private TextBox _txtDtsDir;
        private Button _btnBrowseDtsDir;

        private DataGridView _gridTracks;
        private Button _btnAddFiles;
        private Button _btnUp;
        private Button _btnDown;
        private Button _btnRemove;
        private Button _btnClearTracks;
        private Button _btnAutoNumbers;
        private Button _btnClearNumbers;
        private Button _btnTitlesFromNames;

        private CheckBox _chkOverwriteDts;
        private CheckBox _chkBuildIso;

        private Button _btnConvertOnly;
        private Button _btnBuildAll;
        private Button _btnCancel;
        private Button _btnDoctor;
        private Button _btnLoadJson;
        private Button _btnSaveJson;
        private Button _btnOpenOutput;

        private ProgressBar _progressBar;
        private Label _lblStatus;
        private TextBox _txtLog;

        private BackgroundWorker _worker;
        private CancelToken _cancelToken;
        private PipelineReport _lastReport;

        private sealed class TrackRowItem
        {
            public string SourcePath;
            public string TrackNumber;
            public string Title;
            public string Duration;
            public string Format;
        }

        private readonly List<TrackRowItem> _rows = new List<TrackRowItem>();

        public MainForm(PipelineRequest preload)
        {
            InitializeLayout();
            WireEvents();
            if (preload != null)
            {
                LoadRequestIntoUi(preload);
            }
            else
            {
                UpdatePreviewSlide();
            }
        }

        private void InitializeLayout()
        {
            Text = "DtsDvdMuxer — SurCode DTS / AC3 to DVD ISO";
            Size = new Size(1120, 740);
            MinimumSize = new Size(920, 620);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            BackColor = Color.FromArgb(245, 246, 248);

            // Top profile strip showing locked AudioMuxer-matching parameters
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 42;
            header.BackColor = Color.FromArgb(28, 35, 45);
            header.Padding = new Padding(12, 8, 12, 8);

            Label lblProfile = new Label();
            lblProfile.AutoSize = false;
            lblProfile.Dock = DockStyle.Fill;
            lblProfile.ForeColor = Color.White;
            lblProfile.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblProfile.TextAlign = ContentAlignment.MiddleLeft;
            lblProfile.Text = "Pipeline: WAV->1536k DTS or direct DTS/AC3 -> DVD NTSC 16:9 (853->720x480) -> Baked Arial 36pt Shadow -> VIDEO_TS + DVD.iso";

            _btnDoctor = new Button();
            _btnDoctor.Text = "Check Tools";
            _btnDoctor.Width = 96;
            _btnDoctor.Dock = DockStyle.Right;
            _btnDoctor.FlatStyle = FlatStyle.Flat;
            _btnDoctor.BackColor = Color.FromArgb(52, 66, 84);
            _btnDoctor.ForeColor = Color.White;

            header.Controls.Add(lblProfile);
            header.Controls.Add(_btnDoctor);
            Controls.Add(header);

            // Main container
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 2;
            root.RowCount = 2;
            root.Padding = new Padding(10);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 72f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 28f));

            // Left panel: Cover Image + Preview + Album Metadata + Paths
            Panel leftPanel = BuildLeftPanel();
            root.Controls.Add(leftPanel, 0, 0);

            // Right panel: Tracks grid + controls
            Panel rightPanel = BuildRightPanel();
            root.Controls.Add(rightPanel, 1, 0);

            // Bottom panel: Execute controls + Progress + Log
            Panel bottomPanel = BuildBottomPanel();
            root.SetColumnSpan(bottomPanel, 2);
            root.Controls.Add(bottomPanel, 0, 1);

            Controls.Add(root);
            root.BringToFront();
        }

        private Panel BuildLeftPanel()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Padding = new Padding(6);
            panel.BackColor = Color.White;
            panel.BorderStyle = BorderStyle.FixedSingle;

            int y = 10;
            Label lblCover = new Label();
            lblCover.Text = "Album Cover Image (drag image here or onto preview):";
            lblCover.Location = new Point(10, y);
            lblCover.AutoSize = true;
            lblCover.Font = new Font(Font, FontStyle.Bold);
            panel.Controls.Add(lblCover);
            y += 22;

            _txtCoverPath = new TextBox();
            _txtCoverPath.Location = new Point(10, y);
            _txtCoverPath.Width = 275;
            _txtCoverPath.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtCoverPath.AllowDrop = true;
            panel.Controls.Add(_txtCoverPath);

            _btnBrowseCover = new Button();
            _btnBrowseCover.Text = "Browse...";
            _btnBrowseCover.Location = new Point(292, y - 1);
            _btnBrowseCover.Width = 72;
            _btnBrowseCover.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            panel.Controls.Add(_btnBrowseCover);

            _btnClearCover = new Button();
            _btnClearCover.Text = "Clear";
            _btnClearCover.Location = new Point(368, y - 1);
            _btnClearCover.Width = 54;
            _btnClearCover.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            panel.Controls.Add(_btnClearCover);
            y += 30;

            _picPreview = new PictureBox();
            _picPreview.Location = new Point(10, y);
            _picPreview.Size = new Size(412, 232);
            _picPreview.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _picPreview.SizeMode = PictureBoxSizeMode.Zoom;
            _picPreview.BackColor = Color.Black;
            _picPreview.BorderStyle = BorderStyle.FixedSingle;
            _picPreview.AllowDrop = true;
            panel.Controls.Add(_picPreview);
            y += 236;

            _lblPreviewCaption = new Label();
            _lblPreviewCaption.Location = new Point(10, y);
            _lblPreviewCaption.Size = new Size(412, 18);
            _lblPreviewCaption.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblPreviewCaption.ForeColor = Color.DimGray;
            _lblPreviewCaption.Text = "Live 853x480 slide preview (select any track row on the right)";
            panel.Controls.Add(_lblPreviewCaption);
            y += 24;

            Label lblArtist = new Label();
            lblArtist.Text = "Artist:";
            lblArtist.Location = new Point(10, y + 3);
            lblArtist.Width = 65;
            panel.Controls.Add(lblArtist);

            _txtArtist = new TextBox();
            _txtArtist.Location = new Point(80, y);
            _txtArtist.Width = 342;
            _txtArtist.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            panel.Controls.Add(_txtArtist);
            y += 28;

            Label lblAlbum = new Label();
            lblAlbum.Text = "Album:";
            lblAlbum.Location = new Point(10, y + 3);
            lblAlbum.Width = 65;
            panel.Controls.Add(lblAlbum);

            _txtAlbum = new TextBox();
            _txtAlbum.Location = new Point(80, y);
            _txtAlbum.Width = 342;
            _txtAlbum.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            panel.Controls.Add(_txtAlbum);
            y += 28;

            Label lblOut = new Label();
            lblOut.Text = "Output Dir:";
            lblOut.Location = new Point(10, y + 3);
            lblOut.Width = 68;
            panel.Controls.Add(lblOut);

            _txtOutDir = new TextBox();
            _txtOutDir.Location = new Point(80, y);
            _txtOutDir.Width = 264;
            _txtOutDir.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            panel.Controls.Add(_txtOutDir);

            _btnBrowseOutDir = new Button();
            _btnBrowseOutDir.Text = "Folder...";
            _btnBrowseOutDir.Location = new Point(350, y - 1);
            _btnBrowseOutDir.Width = 72;
            _btnBrowseOutDir.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            panel.Controls.Add(_btnBrowseOutDir);
            y += 28;

            Label lblDts = new Label();
            lblDts.Text = "DTS Dir:";
            lblDts.Location = new Point(10, y + 3);
            lblDts.Width = 68;
            panel.Controls.Add(lblDts);

            _txtDtsDir = new TextBox();
            _txtDtsDir.Location = new Point(80, y);
            _txtDtsDir.Width = 264;
            _txtDtsDir.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            panel.Controls.Add(_txtDtsDir);

            _btnBrowseDtsDir = new Button();
            _btnBrowseDtsDir.Text = "Folder...";
            _btnBrowseDtsDir.Location = new Point(350, y - 1);
            _btnBrowseDtsDir.Width = 72;
            _btnBrowseDtsDir.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            panel.Controls.Add(_btnBrowseDtsDir);
            y += 28;

            _chkOverwriteDts = new CheckBox();
            _chkOverwriteDts.Text = "Overwrite existing .dts files";
            _chkOverwriteDts.Checked = true;
            _chkOverwriteDts.AutoSize = true;
            _chkOverwriteDts.Location = new Point(10, y);
            panel.Controls.Add(_chkOverwriteDts);

            _chkBuildIso = new CheckBox();
            _chkBuildIso.Text = "Create DVD.iso (ImgBurn)";
            _chkBuildIso.Checked = true;
            _chkBuildIso.AutoSize = true;
            _chkBuildIso.Location = new Point(215, y);
            panel.Controls.Add(_chkBuildIso);

            // Ensure anchors align properly with initial width
            panel.Size = new Size(440, 470);
            return panel;
        }

        private Panel BuildRightPanel()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Padding = new Padding(8);
            panel.BackColor = Color.White;
            panel.BorderStyle = BorderStyle.FixedSingle;

            Label lblTracks = new Label();
            lblTracks.Text = "Tracks (drag WAV/FLAC to convert, or core .dts/.ac3 directly; edit Title / # inline):";
            lblTracks.Dock = DockStyle.Top;
            lblTracks.Height = 22;
            lblTracks.Font = new Font(Font, FontStyle.Bold);

            FlowLayoutPanel toolbar = new FlowLayoutPanel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 36;
            toolbar.WrapContents = false;

            _btnAddFiles = new Button { Text = "+ Add Audio", Width = 96, Height = 28 };
            _btnUp = new Button { Text = "Up", Width = 50, Height = 28 };
            _btnDown = new Button { Text = "Down", Width = 54, Height = 28 };
            _btnRemove = new Button { Text = "Remove", Width = 68, Height = 28 };
            _btnClearTracks = new Button { Text = "Clear", Width = 56, Height = 28 };
            _btnAutoNumbers = new Button { Text = "Auto # (01..)", Width = 88, Height = 28 };
            _btnClearNumbers = new Button { Text = "Clear #", Width = 64, Height = 28 };
            _btnTitlesFromNames = new Button { Text = "Reset Titles", Width = 86, Height = 28 };

            toolbar.Controls.AddRange(new Control[]
            {
                _btnAddFiles, _btnUp, _btnDown, _btnRemove, _btnClearTracks,
                _btnAutoNumbers, _btnClearNumbers, _btnTitlesFromNames
            });

            _gridTracks = new DataGridView();
            _gridTracks.Dock = DockStyle.Fill;
            _gridTracks.AllowUserToAddRows = false;
            _gridTracks.AllowUserToDeleteRows = false;
            _gridTracks.MultiSelect = false;
            _gridTracks.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _gridTracks.RowHeadersVisible = false;
            _gridTracks.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _gridTracks.AllowDrop = true;
            _gridTracks.BackgroundColor = Color.White;

            DataGridViewTextBoxColumn colIdx = new DataGridViewTextBoxColumn { HeaderText = "Idx", ReadOnly = true, FillWeight = 10 };
            DataGridViewTextBoxColumn colNum = new DataGridViewTextBoxColumn { HeaderText = "Track #", ReadOnly = false, FillWeight = 16 };
            DataGridViewTextBoxColumn colTitle = new DataGridViewTextBoxColumn { HeaderText = "Track Title (Baked Text)", ReadOnly = false, FillWeight = 40 };
            DataGridViewTextBoxColumn colDur = new DataGridViewTextBoxColumn { HeaderText = "Duration", ReadOnly = true, FillWeight = 18 };
            DataGridViewTextBoxColumn colFile = new DataGridViewTextBoxColumn { HeaderText = "Source File", ReadOnly = true, FillWeight = 32 };
            _gridTracks.Columns.AddRange(new DataGridViewColumn[] { colIdx, colNum, colTitle, colDur, colFile });

            panel.Controls.Add(_gridTracks);
            panel.Controls.Add(toolbar);
            panel.Controls.Add(lblTracks);
            return panel;
        }

        private Panel BuildBottomPanel()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Padding = new Padding(4);

            Panel actionRow = new Panel();
            actionRow.Dock = DockStyle.Top;
            actionRow.Height = 38;

            _btnBuildAll = new Button
            {
                Text = "Build DTS + DVD + ISO",
                Width = 170,
                Height = 30,
                Location = new Point(0, 4),
                BackColor = Color.FromArgb(24, 110, 195),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font(Font, FontStyle.Bold)
            };
            _btnConvertOnly = new Button { Text = "Convert WAV -> DTS Only", Width = 160, Height = 30, Location = new Point(178, 4) };
            _btnCancel = new Button { Text = "Cancel", Width = 80, Height = 30, Location = new Point(346, 4), Enabled = false };
            _btnLoadJson = new Button { Text = "Load Job JSON...", Width = 118, Height = 30, Location = new Point(450, 4) };
            _btnSaveJson = new Button { Text = "Export Job JSON...", Width = 126, Height = 30, Location = new Point(574, 4) };
            _btnOpenOutput = new Button { Text = "Open Output", Width = 98, Height = 30, Location = new Point(706, 4), Enabled = false };

            actionRow.Controls.AddRange(new Control[]
            {
                _btnBuildAll, _btnConvertOnly, _btnCancel, _btnLoadJson, _btnSaveJson, _btnOpenOutput
            });

            Panel statusRow = new Panel();
            statusRow.Dock = DockStyle.Top;
            statusRow.Height = 26;

            _progressBar = new ProgressBar();
            _progressBar.Location = new Point(0, 4);
            _progressBar.Size = new Size(340, 18);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 100;

            _lblStatus = new Label();
            _lblStatus.Location = new Point(350, 4);
            _lblStatus.Width = 720;
            _lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblStatus.Text = "Ready.";

            statusRow.Controls.Add(_progressBar);
            statusRow.Controls.Add(_lblStatus);

            _txtLog = new TextBox();
            _txtLog.Dock = DockStyle.Fill;
            _txtLog.Multiline = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.ReadOnly = true;
            _txtLog.Font = new Font("Consolas", 8.5f);
            _txtLog.BackColor = Color.FromArgb(20, 24, 28);
            _txtLog.ForeColor = Color.FromArgb(220, 228, 236);

            panel.Controls.Add(_txtLog);
            panel.Controls.Add(statusRow);
            panel.Controls.Add(actionRow);
            return panel;
        }

        private void WireEvents()
        {
            _btnDoctor.Click += delegate { RunDoctorDialog(); };

            _btnBrowseCover.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif|All files|*.*";
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtCoverPath.Text = ofd.FileName;
                        UpdatePreviewSlide();
                    }
                }
            };
            _btnClearCover.Click += delegate
            {
                _txtCoverPath.Text = string.Empty;
                UpdatePreviewSlide();
            };

            AttachImageDrop(_picPreview);
            AttachImageDrop(_txtCoverPath);

            _btnBrowseOutDir.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    if (Directory.Exists(_txtOutDir.Text)) fbd.SelectedPath = _txtOutDir.Text;
                    if (fbd.ShowDialog(this) == DialogResult.OK) _txtOutDir.Text = fbd.SelectedPath;
                }
            };

            _btnBrowseDtsDir.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    if (Directory.Exists(_txtDtsDir.Text)) fbd.SelectedPath = _txtDtsDir.Text;
                    if (fbd.ShowDialog(this) == DialogResult.OK) _txtDtsDir.Text = fbd.SelectedPath;
                }
            };

            _txtArtist.TextChanged += delegate { UpdatePreviewSlide(); };
            _txtAlbum.TextChanged += delegate { UpdatePreviewSlide(); };
            _txtCoverPath.TextChanged += delegate { UpdatePreviewSlide(); };

            _btnAddFiles.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Multiselect = true;
                    ofd.Filter = "Audio (WAV / DTS / AC3 / FLAC)|*.wav;*.dts;*.ac3;*.flac;*.w64|All files|*.*";
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        AddAudioFiles(ofd.FileNames);
                    }
                }
            };

            _gridTracks.DragEnter += delegate(object s, DragEventArgs e)
            {
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            _gridTracks.DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) AddAudioFiles(files);
            };
            _gridTracks.SelectionChanged += delegate { UpdatePreviewSlide(); };
            _gridTracks.CellEndEdit += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex >= 0 && e.RowIndex < _rows.Count)
                {
                    if (e.ColumnIndex == 1)
                    {
                        _rows[e.RowIndex].TrackNumber = Convert.ToString(_gridTracks.Rows[e.RowIndex].Cells[1].Value) ?? string.Empty;
                    }
                    else if (e.ColumnIndex == 2)
                    {
                        _rows[e.RowIndex].Title = Convert.ToString(_gridTracks.Rows[e.RowIndex].Cells[2].Value) ?? string.Empty;
                    }
                    UpdatePreviewSlide();
                }
            };

            _btnUp.Click += delegate { MoveSelectedTrack(-1); };
            _btnDown.Click += delegate { MoveSelectedTrack(1); };
            _btnRemove.Click += delegate
            {
                if (_gridTracks.CurrentRow != null && _gridTracks.CurrentRow.Index >= 0)
                {
                    _rows.RemoveAt(_gridTracks.CurrentRow.Index);
                    RefreshGrid();
                    UpdatePreviewSlide();
                }
            };
            _btnClearTracks.Click += delegate
            {
                _rows.Clear();
                RefreshGrid();
                UpdatePreviewSlide();
            };
            _btnAutoNumbers.Click += delegate
            {
                int digits = Math.Max(2, _rows.Count.ToString(CultureInfo.InvariantCulture).Length);
                for (int i = 0; i < _rows.Count; i++)
                {
                    _rows[i].TrackNumber = (i + 1).ToString(new string('0', digits), CultureInfo.InvariantCulture);
                }
                RefreshGrid();
                UpdatePreviewSlide();
            };
            _btnClearNumbers.Click += delegate
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    _rows[i].TrackNumber = string.Empty;
                }
                RefreshGrid();
                UpdatePreviewSlide();
            };
            _btnTitlesFromNames.Click += delegate
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    _rows[i].Title = Path.GetFileNameWithoutExtension(_rows[i].SourcePath);
                }
                RefreshGrid();
                UpdatePreviewSlide();
            };

            _btnConvertOnly.Click += delegate { StartExecution(true); };
            _btnBuildAll.Click += delegate { StartExecution(false); };
            _btnCancel.Click += delegate
            {
                if (_cancelToken != null) _cancelToken.Cancel();
                _btnCancel.Enabled = false;
                AppendLog("Cancelling current operation...");
            };
            _btnLoadJson.Click += delegate { LoadJsonDialog(); };
            _btnSaveJson.Click += delegate { SaveJsonDialog(); };
            _btnOpenOutput.Click += delegate
            {
                string dir = _txtOutDir.Text.Trim();
                if (_lastReport != null && !string.IsNullOrEmpty(_lastReport.OutputDir)) dir = _lastReport.OutputDir;
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start("explorer.exe", dir);
                }
            };
        }

        private void AttachImageDrop(Control c)
        {
            c.DragEnter += delegate(object s, DragEventArgs e)
            {
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            c.DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && File.Exists(files[0]))
                {
                    _txtCoverPath.Text = files[0];
                    UpdatePreviewSlide();
                }
            };
        }

        private void AddAudioFiles(string[] files)
        {
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            ToolPaths tools = ToolLocator.Discover(null);
            CancelToken probeCancel = new CancelToken();

            for (int i = 0; i < files.Length; i++)
            {
                string f = files[i];
                if (!File.Exists(f)) continue;
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".wav" && ext != ".dts" && ext != ".ac3" && ext != ".flac" && ext != ".w64") continue;

                TrackRowItem item = new TrackRowItem();
                item.SourcePath = Path.GetFullPath(f);
                item.TrackNumber = string.Empty;
                item.Title = Path.GetFileNameWithoutExtension(f);
                item.Duration = "";
                item.Format = ext.TrimStart('.').ToUpperInvariant();

                if (!string.IsNullOrEmpty(tools.MediaInfoExe))
                {
                    try
                    {
                        AudioProbeInfo info = MediaProber.Probe(tools, item.SourcePath, null, probeCancel);
                        item.Duration = info.Duration;
                        item.Format = info.AudioListFormat;
                    }
                    catch { }
                }
                _rows.Add(item);
            }

            if (string.IsNullOrWhiteSpace(_txtOutDir.Text) && _rows.Count > 0)
            {
                _txtOutDir.Text = Path.GetDirectoryName(_rows[0].SourcePath);
            }
            RefreshGrid();
            UpdatePreviewSlide();
        }

        private void MoveSelectedTrack(int delta)
        {
            if (_gridTracks.CurrentRow == null) return;
            int idx = _gridTracks.CurrentRow.Index;
            int target = idx + delta;
            if (idx < 0 || target < 0 || target >= _rows.Count) return;

            TrackRowItem item = _rows[idx];
            _rows.RemoveAt(idx);
            _rows.Insert(target, item);
            RefreshGrid();
            _gridTracks.ClearSelection();
            _gridTracks.Rows[target].Selected = true;
            _gridTracks.CurrentCell = _gridTracks.Rows[target].Cells[0];
            UpdatePreviewSlide();
        }

        private void RefreshGrid()
        {
            int selected = _gridTracks.CurrentRow != null ? _gridTracks.CurrentRow.Index : -1;
            _gridTracks.Rows.Clear();
            for (int i = 0; i < _rows.Count; i++)
            {
                TrackRowItem r = _rows[i];
                _gridTracks.Rows.Add(
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    r.TrackNumber ?? string.Empty,
                    r.Title ?? string.Empty,
                    r.Duration ?? string.Empty,
                    Path.GetFileName(r.SourcePath));
            }
            if (selected >= 0 && selected < _gridTracks.Rows.Count)
            {
                _gridTracks.Rows[selected].Selected = true;
            }
        }

        private void UpdatePreviewSlide()
        {
            try
            {
                int idx = (_gridTracks.CurrentRow != null && _gridTracks.CurrentRow.Index >= 0 && _gridTracks.CurrentRow.Index < _rows.Count)
                    ? _gridTracks.CurrentRow.Index
                    : 0;

                string artist = _txtArtist.Text;
                string album = _txtAlbum.Text;
                string title = idx < _rows.Count ? _rows[idx].Title : "Track Title Preview";
                string trackNum = idx < _rows.Count ? _rows[idx].TrackNumber : string.Empty;

                List<string> titles = new List<string>();
                for (int i = 0; i < _rows.Count; i++) titles.Add(_rows[i].Title);

                string text = SlideRenderer.CreateImageText(
                    artist, album, "", "", "", title, trackNum,
                    PipelineRequest.DefaultTemplate, titles, idx);

                string cover = string.IsNullOrWhiteSpace(_txtCoverPath.Text) ? "DEFAULT" : _txtCoverPath.Text.Trim();
                Image old = _picPreview.Image;
                _picPreview.Image = SlideRenderer.RenderSlideBitmap(cover, text);
                if (old != null) old.Dispose();

                _lblPreviewCaption.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Previewing track {0} (853x480 AudioMuxer slide)",
                    _rows.Count > 0 ? (idx + 1).ToString(CultureInfo.InvariantCulture) : "sample");
            }
            catch
            {
            }
        }

        private PipelineRequest BuildRequestFromUi(bool convertOnly)
        {
            PipelineRequest req = new PipelineRequest();
            req.CoverImagePath = string.IsNullOrWhiteSpace(_txtCoverPath.Text) ? "DEFAULT" : _txtCoverPath.Text.Trim();
            req.Artist = _txtArtist.Text.Trim();
            req.Album = _txtAlbum.Text.Trim();
            req.OutputDir = string.IsNullOrWhiteSpace(_txtOutDir.Text) ? null : _txtOutDir.Text.Trim();
            req.DtsOutputDir = string.IsNullOrWhiteSpace(_txtDtsDir.Text) ? null : _txtDtsDir.Text.Trim();
            req.OverwriteDts = _chkOverwriteDts.Checked;
            req.BuildIso = !convertOnly && _chkBuildIso.Checked;
            req.ConvertOnly = convertOnly;
            req.VolumeLabel = "DVD";

            for (int i = 0; i < _rows.Count; i++)
            {
                TrackSpec t = new TrackSpec();
                t.SourcePath = _rows[i].SourcePath;
                t.Title = _rows[i].Title;
                t.TrackNumber = _rows[i].TrackNumber;
                req.Tracks.Add(t);
            }
            return req;
        }

        private void LoadRequestIntoUi(PipelineRequest req)
        {
            _txtCoverPath.Text = string.Equals(req.CoverImagePath, "DEFAULT", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : (req.CoverImagePath ?? string.Empty);
            _txtArtist.Text = req.Artist ?? string.Empty;
            _txtAlbum.Text = req.Album ?? string.Empty;
            _txtOutDir.Text = req.OutputDir ?? string.Empty;
            _txtDtsDir.Text = req.DtsOutputDir ?? string.Empty;
            _chkOverwriteDts.Checked = req.OverwriteDts;
            _chkBuildIso.Checked = req.BuildIso;

            _rows.Clear();
            List<TrackSpec> resolved = DvdAuthorPipeline.BuildResolvedTracks(req);
            for (int i = 0; i < resolved.Count; i++)
            {
                TrackRowItem r = new TrackRowItem();
                r.SourcePath = resolved[i].SourcePath ?? resolved[i].DtsPath;
                r.TrackNumber = resolved[i].TrackNumber;
                r.Title = resolved[i].Title;
                r.Duration = resolved[i].DurationOverride ?? "";
                r.Format = "";
                _rows.Add(r);
            }
            RefreshGrid();
            UpdatePreviewSlide();
        }

        private sealed class UiLogger : IPipelineLogger
        {
            private readonly MainForm _form;

            public UiLogger(MainForm form)
            {
                _form = form;
            }

            public void Stage(string stageName, int percent, string message)
            {
                if (_form.IsHandleCreated)
                {
                    _form.BeginInvoke(new MethodInvoker(delegate
                    {
                        _form._progressBar.Value = Math.Max(0, Math.Min(100, percent));
                        _form._lblStatus.Text = message;
                        _form.AppendLog("[" + percent + "%] " + message);
                    }));
                }
            }

            public void Log(string message)
            {
                if (_form.IsHandleCreated)
                {
                    _form.BeginInvoke(new MethodInvoker(delegate
                    {
                        _form.AppendLog(message);
                    }));
                }
            }
        }

        private void StartExecution(bool convertOnly)
        {
            if (_worker != null && _worker.IsBusy) return;
            if (_rows.Count == 0)
            {
                MessageBox.Show(this, "Add at least one WAV or DTS track first.", "DtsDvdMuxer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            PipelineRequest req = BuildRequestFromUi(convertOnly);
            if (!convertOnly && string.IsNullOrEmpty(req.OutputDir))
            {
                req.OutputDir = Path.GetDirectoryName(_rows[0].SourcePath);
                _txtOutDir.Text = req.OutputDir;
            }

            _txtLog.Clear();
            _progressBar.Value = 0;
            _btnBuildAll.Enabled = false;
            _btnConvertOnly.Enabled = false;
            _btnCancel.Enabled = true;
            _btnOpenOutput.Enabled = false;

            _cancelToken = new CancelToken();
            _worker = new BackgroundWorker();
            _worker.DoWork += delegate(object s, DoWorkEventArgs e)
            {
                e.Result = DvdAuthorPipeline.Execute(req, new UiLogger(this), _cancelToken);
            };
            _worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                _btnBuildAll.Enabled = true;
                _btnConvertOnly.Enabled = true;
                _btnCancel.Enabled = false;

                PipelineReport report = e.Error != null ? null : (e.Result as PipelineReport);
                _lastReport = report;
                if (e.Error != null)
                {
                    _lblStatus.Text = "Error: " + e.Error.Message;
                    AppendLog("ERROR: " + e.Error.Message);
                    MessageBox.Show(this, e.Error.Message, "DtsDvdMuxer Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else if (report != null && report.Success)
                {
                    _progressBar.Value = 100;
                    _btnOpenOutput.Enabled = !string.IsNullOrEmpty(report.OutputDir) || report.DtsFiles.Count > 0;
                    if (req.ConvertOnly)
                    {
                        _lblStatus.Text = "Converted " + report.DtsFiles.Count + " DTS file(s).";
                        // Automatically point rows to the generated .dts files if desired
                        for (int i = 0; i < Math.Min(_rows.Count, report.DtsFiles.Count); i++)
                        {
                            _rows[i].SourcePath = report.DtsFiles[i];
                        }
                        RefreshGrid();
                    }
                    else
                    {
                        _lblStatus.Text = "Done! " + (report.IsoPath ?? report.VideoTsDir);
                    }
                }
                else if (report != null)
                {
                    _lblStatus.Text = "Failed: " + report.Error;
                    AppendLog("FAILED: " + report.Error);
                    MessageBox.Show(this, report.Error, "DtsDvdMuxer Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            _worker.RunWorkerAsync();
        }

        private void RunDoctorDialog()
        {
            ToolPaths p = ToolLocator.Discover(null);
            List<DiagnosticCheck> checks = ToolLocator.RunDoctor(p);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < checks.Count; i++)
            {
                DiagnosticCheck c = checks[i];
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "[{0}] {1}: {2}\r\n",
                    c.Found ? "OK" : "MISSING",
                    c.Name,
                    string.IsNullOrEmpty(c.Path) ? "(not found)" : c.Path);
            }
            MessageBox.Show(this, sb.ToString(), "Toolchain Diagnostics", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void LoadJsonDialog()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "Job JSON|*.json|All files|*.*";
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    PipelineRequest req = Cli.AgentCli.ParseJobJson(ofd.FileName);
                    LoadRequestIntoUi(req);
                }
            }
        }

        private void SaveJsonDialog()
        {
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "Job JSON|*.json";
                sfd.FileName = "job.json";
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    PipelineRequest req = BuildRequestFromUi(false);
                    File.WriteAllText(sfd.FileName, JsonUtil.Serialize(req, true), Encoding.UTF8);
                    AppendLog("Exported job JSON -> " + sfd.FileName);
                }
            }
        }

        private void AppendLog(string line)
        {
            if (_txtLog.IsDisposed) return;
            _txtLog.AppendText(line + "\r\n");
        }
    }
}
