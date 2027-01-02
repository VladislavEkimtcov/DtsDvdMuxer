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

        private ComboBox _cboPreset;
        private Button _btnApplyPreset;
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
        private CheckBox _chkKeepTemp;
        private CheckBox _chkDeterministic;
        private CheckBox _chkAutoNumbers;
        private CheckBox _chkTrackNumberTotal;

        private Button _btnConvertOnly;
        private Button _btnBuildAll;
        private Button _btnDeterministicBuild;
        private Button _btnValidate;
        private Button _btnCancel;
        private Button _btnDoctor;
        private Button _btnLoadJson;
        private Button _btnSaveJson;
        private Button _btnSavePlan;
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

        private sealed class PresetListItem
        {
            public ConversionPreset Preset;

            public override string ToString()
            {
                return Preset != null ? (Preset.Id + " - " + Preset.DisplayName) : string.Empty;
            }
        }

        private static readonly float SystemScale = GetSystemScale();

        private readonly List<TrackRowItem> _rows = new List<TrackRowItem>();
        private string _activePresetId = "dts-1536-iso";
        private string _activeTemplate = PipelineRequest.DefaultTemplate;
        private int _activeDtsBitrateKbps = 1536;
        private string _activeVolumeLabel = "DVD";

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
            // Text-bearing controls size themselves to their font; the few literal sizes are logical (96 DPI)
            // pixels passed through Scaled(). WinForms auto-scaling is off because it scales TextBox margins twice.
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;

            Text = "DtsDvdMuxer — SurCode DTS / AC3 to DVD ISO";
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            BackColor = Color.FromArgb(245, 246, 248);

            // Top profile strip showing locked AudioMuxer-matching parameters
            TableLayoutPanel header = NewTable(2);
            header.Dock = DockStyle.Top;
            header.AutoSize = true;
            header.BackColor = Color.FromArgb(28, 35, 45);
            header.Padding = ScaledPadding(10, 5);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblProfile = new Label();
            lblProfile.Dock = DockStyle.Fill;
            lblProfile.AutoSize = true;
            lblProfile.ForeColor = Color.White;
            lblProfile.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblProfile.TextAlign = ContentAlignment.MiddleLeft;
            lblProfile.Text = "Pipeline: WAV->1536k DTS or direct DTS/AC3 -> DVD NTSC 16:9 (853->720x480) -> Baked Arial 36pt Shadow -> DVD.iso";

            _btnDoctor = NewButton("Check Tools");
            _btnDoctor.FlatStyle = FlatStyle.Flat;
            _btnDoctor.BackColor = Color.FromArgb(52, 66, 84);
            _btnDoctor.ForeColor = Color.White;

            header.Controls.Add(lblProfile, 0, 0);
            header.Controls.Add(_btnDoctor, 1, 0);

            // Main container
            TableLayoutPanel root = NewTable(2);
            root.Dock = DockStyle.Fill;
            root.Padding = ScaledPadding(8, 8);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 72f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 28f));

            // Left: cover, preview, metadata, paths. Right: tracks. Bottom: actions, progress, log.
            root.Controls.Add(BuildLeftPanel(), 0, 0);
            root.Controls.Add(BuildRightPanel(), 1, 0);
            Control bottomPanel = BuildBottomPanel();
            root.Controls.Add(bottomPanel, 0, 1);
            root.SetColumnSpan(bottomPanel, 2);

            Controls.Add(root);
            Controls.Add(header);

            ResumeLayout(false);
            PerformLayout();
            ApplyInitialWindowSize();
        }

        /// <summary>
        /// Sizes the window for the current DPI, never exceeding the work area
        /// (e.g. 4K at 300% has only about 1217x720 logical pixels available).
        /// </summary>
        private void ApplyInitialWindowSize()
        {

            // CenterScreen opens on the monitor containing the cursor.
            Size available = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            MinimumSize = FitWithin(920, 620, available);
            Size = FitWithin(1120, 740, available);
        }

        private static float GetSystemScale()
        {
            // Use the screen DC: Control.CreateGraphics() would create the window handle before the form is sized.
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                return g.DpiX / 96f;
            }
        }

        private static int Scaled(int logicalPixels)
        {
            return (int)Math.Round(logicalPixels * SystemScale);
        }

        private static Padding ScaledPadding(int horizontal, int vertical)
        {
            return new Padding(Scaled(horizontal), Scaled(vertical), Scaled(horizontal), Scaled(vertical));
        }

        private static Size FitWithin(int logicalWidth, int logicalHeight, Size available)
        {
            return new Size(
                Math.Min(Scaled(logicalWidth), available.Width),
                Math.Min(Scaled(logicalHeight), available.Height));
        }

        private static TableLayoutPanel NewTable(int columns)
        {
            TableLayoutPanel table = new TableLayoutPanel();
            table.ColumnCount = columns;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            return table;
        }

        private static Button NewButton(string text)
        {
            Button button = new Button();
            button.Text = text;
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.Padding = ScaledPadding(4, 1);
            button.Margin = ScaledPadding(2, 2);
            button.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            return button;
        }

        private static FlowLayoutPanel NewButtonRow(params Control[] controls)
        {
            FlowLayoutPanel row = new FlowLayoutPanel();
            row.Dock = DockStyle.Fill;
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.WrapContents = true;
            row.Margin = Padding.Empty;
            row.Controls.AddRange(controls);
            return row;
        }

        private static TextBox AddFieldRow(TableLayoutPanel table, int row, string caption, Button button)
        {
            Label label = new Label();
            label.Text = caption;
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left;
            table.Controls.Add(label, 0, row);

            TextBox box = new TextBox();
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            box.Margin = ScaledPadding(2, 2);
            table.Controls.Add(box, 1, row);

            if (button != null)
            {
                table.Controls.Add(button, 2, row);
            }
            else
            {
                table.SetColumnSpan(box, 2);
            }
            return box;
        }

        private Control BuildLeftPanel()
        {
            TableLayoutPanel panel = NewTable(3);
            panel.Dock = DockStyle.Fill;
            panel.Padding = ScaledPadding(6, 6);
            panel.BackColor = Color.White;
            panel.BorderStyle = BorderStyle.FixedSingle;
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < 10; i++)
            {
                // The preview (row 2) absorbs whatever height the other rows leave over.
                panel.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100f) : new RowStyle(SizeType.AutoSize));
            }

            Label lblCover = new Label();
            lblCover.Text = "Album Cover Image (drag image here or onto preview):";
            lblCover.Dock = DockStyle.Fill;
            lblCover.AutoSize = true;
            lblCover.Font = new Font(Font, FontStyle.Bold);
            panel.Controls.Add(lblCover, 0, 0);
            panel.SetColumnSpan(lblCover, 3);

            TableLayoutPanel coverRow = NewTable(3);
            coverRow.Dock = DockStyle.Fill;
            coverRow.AutoSize = true;
            coverRow.Margin = Padding.Empty;
            coverRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            coverRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            coverRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            coverRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _txtCoverPath = new TextBox();
            _txtCoverPath.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _txtCoverPath.Margin = ScaledPadding(2, 2);
            _txtCoverPath.AllowDrop = true;
            _btnBrowseCover = NewButton("Browse...");
            _btnClearCover = NewButton("Clear");
            coverRow.Controls.Add(_txtCoverPath, 0, 0);
            coverRow.Controls.Add(_btnBrowseCover, 1, 0);
            coverRow.Controls.Add(_btnClearCover, 2, 0);
            panel.Controls.Add(coverRow, 0, 1);
            panel.SetColumnSpan(coverRow, 3);

            _picPreview = new PictureBox();
            _picPreview.Dock = DockStyle.Fill;
            _picPreview.SizeMode = PictureBoxSizeMode.Zoom;
            _picPreview.BackColor = Color.Black;
            _picPreview.BorderStyle = BorderStyle.FixedSingle;
            _picPreview.AllowDrop = true;
            panel.Controls.Add(_picPreview, 0, 2);
            panel.SetColumnSpan(_picPreview, 3);

            _lblPreviewCaption = new Label();
            _lblPreviewCaption.Dock = DockStyle.Fill;
            _lblPreviewCaption.AutoSize = true;
            _lblPreviewCaption.ForeColor = Color.DimGray;
            _lblPreviewCaption.Text = "Live 853x480 slide preview (select any track row on the right)";
            panel.Controls.Add(_lblPreviewCaption, 0, 3);
            panel.SetColumnSpan(_lblPreviewCaption, 3);

            Label lblPreset = new Label();
            lblPreset.Text = "Preset:";
            lblPreset.AutoSize = true;
            lblPreset.Anchor = AnchorStyles.Left;
            panel.Controls.Add(lblPreset, 0, 4);

            _cboPreset = new ComboBox();
            _cboPreset.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboPreset.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _cboPreset.Margin = ScaledPadding(2, 2);
            List<ConversionPreset> builtIns = PresetCatalog.GetBuiltInPresets();
            for (int i = 0; i < builtIns.Count; i++)
            {
                _cboPreset.Items.Add(new PresetListItem { Preset = builtIns[i] });
            }
            if (_cboPreset.Items.Count > 0)
            {
                _cboPreset.SelectedIndex = 0;
            }
            panel.Controls.Add(_cboPreset, 1, 4);

            _btnApplyPreset = NewButton("Apply Preset");
            panel.Controls.Add(_btnApplyPreset, 2, 4);

            _btnBrowseOutDir = NewButton("Folder...");
            _btnBrowseDtsDir = NewButton("Folder...");
            _txtArtist = AddFieldRow(panel, 5, "Artist:", null);
            _txtAlbum = AddFieldRow(panel, 6, "Album:", null);
            _txtOutDir = AddFieldRow(panel, 7, "Output Dir:", _btnBrowseOutDir);
            _txtDtsDir = AddFieldRow(panel, 8, "DTS Dir:", _btnBrowseDtsDir);

            _chkOverwriteDts = new CheckBox();
            _chkOverwriteDts.Text = "Overwrite .dts";
            _chkOverwriteDts.Checked = true;
            _chkOverwriteDts.AutoSize = true;

            _chkBuildIso = new CheckBox();
            _chkBuildIso.Text = "Create DVD.iso";
            _chkBuildIso.Checked = true;
            _chkBuildIso.AutoSize = true;

            _chkKeepTemp = new CheckBox();
            _chkKeepTemp.Text = "Keep temp";
            _chkKeepTemp.Checked = false;
            _chkKeepTemp.AutoSize = true;

            _chkDeterministic = new CheckBox();
            _chkDeterministic.Text = "Deterministic";
            _chkDeterministic.Checked = false;
            _chkDeterministic.AutoSize = true;

            _chkAutoNumbers = new CheckBox();
            _chkAutoNumbers.Text = "Auto #";
            _chkAutoNumbers.Checked = false;
            _chkAutoNumbers.AutoSize = true;

            _chkTrackNumberTotal = new CheckBox();
            _chkTrackNumberTotal.Text = "Total #";
            _chkTrackNumberTotal.Checked = false;
            _chkTrackNumberTotal.AutoSize = true;

            FlowLayoutPanel options = NewButtonRow(
                _chkOverwriteDts, _chkBuildIso, _chkKeepTemp, _chkDeterministic, _chkAutoNumbers, _chkTrackNumberTotal);
            panel.Controls.Add(options, 0, 9);
            panel.SetColumnSpan(options, 3);
            panel.RowCount = 10;
            return panel;
        }

        private Control BuildRightPanel()
        {
            TableLayoutPanel panel = NewTable(1);
            panel.Dock = DockStyle.Fill;
            panel.Padding = ScaledPadding(6, 6);
            panel.BackColor = Color.White;
            panel.BorderStyle = BorderStyle.FixedSingle;
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            panel.RowCount = 3;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label lblTracks = new Label();
            lblTracks.Text = "Tracks (drag WAV/FLAC to convert, or core .dts/.ac3 directly; edit Title / # inline):";
            lblTracks.Dock = DockStyle.Fill;
            lblTracks.AutoSize = true;
            lblTracks.Font = new Font(Font, FontStyle.Bold);

            _btnAddFiles = NewButton("+ Add Audio");
            _btnUp = NewButton("Up");
            _btnDown = NewButton("Down");
            _btnRemove = NewButton("Remove");
            _btnClearTracks = NewButton("Clear");
            _btnAutoNumbers = NewButton("Auto # (01..)");
            _btnClearNumbers = NewButton("Clear #");
            _btnTitlesFromNames = NewButton("Reset Titles");
            FlowLayoutPanel toolbar = NewButtonRow(
                _btnAddFiles, _btnUp, _btnDown, _btnRemove, _btnClearTracks,
                _btnAutoNumbers, _btnClearNumbers, _btnTitlesFromNames);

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
            // DataGridView row heights default to fixed pixels; derive them from the font.
            _gridTracks.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            _gridTracks.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            _gridTracks.RowTemplate.Height = Font.Height * 3 / 2;

            DataGridViewTextBoxColumn colIdx = new DataGridViewTextBoxColumn { HeaderText = "Idx", ReadOnly = true, FillWeight = 10 };
            DataGridViewTextBoxColumn colNum = new DataGridViewTextBoxColumn { HeaderText = "Track #", ReadOnly = false, FillWeight = 16 };
            DataGridViewTextBoxColumn colTitle = new DataGridViewTextBoxColumn { HeaderText = "Track Title (Baked Text)", ReadOnly = false, FillWeight = 40 };
            DataGridViewTextBoxColumn colDur = new DataGridViewTextBoxColumn { HeaderText = "Duration", ReadOnly = true, FillWeight = 18 };
            DataGridViewTextBoxColumn colFile = new DataGridViewTextBoxColumn { HeaderText = "Source File", ReadOnly = true, FillWeight = 32 };
            _gridTracks.Columns.AddRange(new DataGridViewColumn[] { colIdx, colNum, colTitle, colDur, colFile });

            panel.Controls.Add(lblTracks, 0, 0);
            panel.Controls.Add(toolbar, 0, 1);
            panel.Controls.Add(_gridTracks, 0, 2);
            return panel;
        }

        private Control BuildBottomPanel()
        {
            TableLayoutPanel panel = NewTable(2);
            panel.Dock = DockStyle.Fill;
            panel.Margin = Padding.Empty;
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32f));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68f));
            panel.RowCount = 3;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _btnBuildAll = NewButton("Build DTS + DVD + ISO");
            _btnBuildAll.BackColor = Color.FromArgb(24, 110, 195);
            _btnBuildAll.ForeColor = Color.White;
            _btnBuildAll.FlatStyle = FlatStyle.Flat;
            _btnBuildAll.Font = new Font(Font, FontStyle.Bold);
            _btnDeterministicBuild = NewButton("Deterministic Build");
            _btnConvertOnly = NewButton("Convert WAV -> DTS Only");
            _btnValidate = NewButton("Validate");
            _btnCancel = NewButton("Cancel");
            _btnCancel.Enabled = false;
            _btnLoadJson = NewButton("Load Job JSON...");
            _btnSaveJson = NewButton("Export Job JSON...");
            _btnSavePlan = NewButton("Save Plan JSON...");
            _btnOpenOutput = NewButton("Open Output");
            _btnOpenOutput.Enabled = false;
            FlowLayoutPanel actionRow = NewButtonRow(
                _btnBuildAll, _btnDeterministicBuild, _btnConvertOnly, _btnValidate, _btnCancel,
                _btnLoadJson, _btnSaveJson, _btnSavePlan, _btnOpenOutput);

            _progressBar = new ProgressBar();
            _progressBar.Height = Scaled(18);
            _progressBar.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 100;

            // Fixed one-line height so long messages end in an ellipsis instead of pushing the log down.
            _lblStatus = new Label();
            _lblStatus.Height = Scaled(20);
            _lblStatus.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _lblStatus.AutoEllipsis = true;
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.Text = "Ready.";

            _txtLog = new TextBox();
            _txtLog.Dock = DockStyle.Fill;
            _txtLog.Multiline = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.ReadOnly = true;
            _txtLog.Font = new Font("Consolas", 8.5f);
            _txtLog.BackColor = Color.FromArgb(20, 24, 28);
            _txtLog.ForeColor = Color.FromArgb(220, 228, 236);

            panel.Controls.Add(actionRow, 0, 0);
            panel.SetColumnSpan(actionRow, 2);
            panel.Controls.Add(_progressBar, 0, 1);
            panel.Controls.Add(_lblStatus, 1, 1);
            panel.Controls.Add(_txtLog, 0, 2);
            panel.SetColumnSpan(_txtLog, 2);
            return panel;
        }

        private void WireEvents()
        {
            _btnDoctor.Click += delegate { RunDoctorDialog(); };
            _btnApplyPreset.Click += delegate { ApplySelectedPreset(); };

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

            _btnConvertOnly.Click += delegate { StartExecution(true, false); };
            _btnBuildAll.Click += delegate { StartExecution(false, false); };
            _btnDeterministicBuild.Click += delegate
            {
                _chkDeterministic.Checked = true;
                StartExecution(false, true);
            };
            _btnValidate.Click += delegate { RunValidationDialog(); };
            _btnCancel.Click += delegate
            {
                if (_cancelToken != null) _cancelToken.Cancel();
                _btnCancel.Enabled = false;
                AppendLog("Cancelling current operation...");
            };
            _btnLoadJson.Click += delegate { LoadJsonDialog(); };
            _btnSaveJson.Click += delegate { SaveJsonDialog(); };
            _btnSavePlan.Click += delegate { SavePlanJsonDialog(); };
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
                    string.IsNullOrEmpty(_activeTemplate) ? PipelineRequest.DefaultTemplate : _activeTemplate,
                    titles, idx);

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
            req.PresetId = string.IsNullOrEmpty(_activePresetId) ? null : _activePresetId;
            req.Template = string.IsNullOrEmpty(_activeTemplate) ? PipelineRequest.DefaultTemplate : _activeTemplate;
            req.DtsBitrateKbps = _activeDtsBitrateKbps;
            req.VolumeLabel = string.IsNullOrEmpty(_activeVolumeLabel) ? "DVD" : _activeVolumeLabel;
            req.OverwriteDts = _chkOverwriteDts.Checked;
            req.BuildIso = !convertOnly && _chkBuildIso.Checked;
            req.KeepTemp = _chkKeepTemp.Checked;
            req.Deterministic = _chkDeterministic.Checked;
            req.AutoTrackNumbers = _chkAutoNumbers.Checked;
            req.TrackNumberTotal = _chkTrackNumberTotal.Checked;
            req.ConvertOnly = convertOnly;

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

        private void ApplySelectedPreset()
        {
            PresetListItem item = _cboPreset.SelectedItem as PresetListItem;
            if (item == null || item.Preset == null) return;

            ConversionPreset p = item.Preset;
            PipelineRequest req = BuildRequestFromUi(p.ConvertOnly);
            PresetCatalog.ApplyPreset(req, p, true);

            _activePresetId = req.PresetId;
            _activeTemplate = string.IsNullOrEmpty(req.Template) ? PipelineRequest.DefaultTemplate : req.Template;
            _activeDtsBitrateKbps = req.DtsBitrateKbps > 0 ? req.DtsBitrateKbps : 1536;
            _activeVolumeLabel = string.IsNullOrEmpty(req.VolumeLabel) ? "DVD" : req.VolumeLabel;

            _chkOverwriteDts.Checked = req.OverwriteDts;
            _chkBuildIso.Checked = req.BuildIso;
            _chkKeepTemp.Checked = req.KeepTemp;
            _chkAutoNumbers.Checked = req.AutoTrackNumbers;
            _chkTrackNumberTotal.Checked = req.TrackNumberTotal;

            UpdatePreviewSlide();
            _lblStatus.Text = "Applied preset: " + p.Id + " (" + p.DisplayName + ")";
            AppendLog("Applied preset '" + p.Id + "': mode=" + p.AudioMode +
                ", bitrate=" + _activeDtsBitrateKbps + "kbps, iso=" + req.BuildIso +
                ", keepTemp=" + req.KeepTemp + ", auto#=" + req.AutoTrackNumbers +
                ", total#=" + req.TrackNumberTotal + ", label=" + _activeVolumeLabel);
            if (!string.IsNullOrEmpty(p.Notes))
            {
                AppendLog("  Note: " + p.Notes);
            }
        }

        private void SelectPresetInCombo(string presetId)
        {
            if (string.IsNullOrEmpty(presetId) || _cboPreset == null) return;
            for (int i = 0; i < _cboPreset.Items.Count; i++)
            {
                PresetListItem item = _cboPreset.Items[i] as PresetListItem;
                if (item != null && item.Preset != null &&
                    string.Equals(item.Preset.Id, presetId, StringComparison.OrdinalIgnoreCase))
                {
                    _cboPreset.SelectedIndex = i;
                    return;
                }
            }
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
            _activePresetId = req.PresetId;
            _activeTemplate = string.IsNullOrEmpty(req.Template) ? PipelineRequest.DefaultTemplate : req.Template;
            _activeDtsBitrateKbps = req.DtsBitrateKbps > 0 ? req.DtsBitrateKbps : 1536;
            _activeVolumeLabel = string.IsNullOrEmpty(req.VolumeLabel) ? "DVD" : req.VolumeLabel;
            SelectPresetInCombo(req.PresetId);
            _chkOverwriteDts.Checked = req.OverwriteDts;
            _chkBuildIso.Checked = req.BuildIso;
            _chkKeepTemp.Checked = req.KeepTemp;
            _chkDeterministic.Checked = req.Deterministic;
            _chkAutoNumbers.Checked = req.AutoTrackNumbers;
            _chkTrackNumberTotal.Checked = req.TrackNumberTotal;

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

        private void StartExecution(bool convertOnly, bool forceDeterministic)
        {
            if (_worker != null && _worker.IsBusy) return;
            if (_rows.Count == 0)
            {
                MessageBox.Show(this, "Add at least one WAV or DTS track first.", "DtsDvdMuxer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            PipelineRequest req = BuildRequestFromUi(convertOnly);
            if (forceDeterministic)
            {
                req.Deterministic = true;
            }
            if (!convertOnly && string.IsNullOrEmpty(req.OutputDir))
            {
                req.OutputDir = Path.GetDirectoryName(_rows[0].SourcePath);
                _txtOutDir.Text = req.OutputDir;
            }

            _txtLog.Clear();
            _progressBar.Value = 0;
            _btnBuildAll.Enabled = false;
            _btnDeterministicBuild.Enabled = false;
            _btnConvertOnly.Enabled = false;
            _btnValidate.Enabled = false;
            _btnApplyPreset.Enabled = false;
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
                _btnDeterministicBuild.Enabled = true;
                _btnConvertOnly.Enabled = true;
                _btnValidate.Enabled = true;
                _btnApplyPreset.Enabled = true;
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

        private void RunValidationDialog()
        {
            PipelineRequest req = BuildRequestFromUi(false);
            ValidationResult result = DvdAuthorPipeline.ValidateRequest(req, null);
            StringBuilder sb = new StringBuilder();
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "Validation {0}: {1} error(s), {2} warning(s)\r\n",
                result.Ok ? "PASSED" : "FAILED",
                result.Errors.Count,
                result.Warnings.Count);
            if (!string.IsNullOrEmpty(result.DeterministicWorkDir))
            {
                sb.AppendLine("Deterministic workDir: " + result.DeterministicWorkDir);
            }
            for (int i = 0; i < result.Errors.Count; i++)
            {
                ValidationIssue err = result.Errors[i];
                sb.AppendFormat(CultureInfo.InvariantCulture, "[ERROR] {0}: {1}\r\n", err.Code, err.Message);
            }
            for (int i = 0; i < result.Warnings.Count; i++)
            {
                ValidationIssue warn = result.Warnings[i];
                sb.AppendFormat(CultureInfo.InvariantCulture, "[WARN] {0}: {1}\r\n", warn.Code, warn.Message);
            }

            AppendLog(sb.ToString().TrimEnd());
            _lblStatus.Text = result.Ok
                ? ("Validation passed (" + result.Warnings.Count.ToString(CultureInfo.InvariantCulture) + " warning(s)).")
                : ("Validation failed (" + result.Errors.Count.ToString(CultureInfo.InvariantCulture) + " error(s)).");
            MessageBox.Show(
                this,
                sb.ToString(),
                "Preflight Validation",
                MessageBoxButtons.OK,
                result.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private void SavePlanJsonDialog()
        {
            PipelineRequest req = BuildRequestFromUi(false);
            ValidationResult validation = DvdAuthorPipeline.ValidateRequest(req, null);
            if (!validation.Ok)
            {
                RunValidationDialog();
                return;
            }

            try
            {
                List<TrackSpec> resolved = DvdAuthorPipeline.BuildResolvedTracks(req);
                ToolPaths tools = ToolLocator.Discover(req.ToolsDirOverride);
                List<AudioProbeInfo> probes = new List<AudioProbeInfo>();
                CancelToken cancel = new CancelToken();

                for (int i = 0; i < resolved.Count; i++)
                {
                    TrackSpec t = resolved[i];
                    if (!string.IsNullOrEmpty(t.DurationOverride))
                    {
                        AudioProbeInfo p = new AudioProbeInfo();
                        p.FilePath = t.DtsPath ?? t.SourcePath;
                        p.Duration = t.DurationOverride;
                        int kbps = t.BitRateKbpsOverride > 0 ? t.BitRateKbpsOverride : 1509;
                        p.BitRateKbps = kbps;
                        p.BitRateString = kbps + " Kbps";
                        p.AudioListFormat = "DTS | 48000Hz | " + p.BitRateString + " | 6Ch";
                        probes.Add(p);
                    }
                    else
                    {
                        string f = Path.GetFullPath(t.DtsPath ?? t.SourcePath);
                        probes.Add(MediaProber.Probe(tools, f, null, cancel));
                    }
                }

                string workDir = req.Deterministic
                    ? DvdAuthorPipeline.ComputeDeterministicWorkDir(req, resolved)
                    : Path.Combine(Path.GetTempPath(), "DtsDvdMuxer_Plan");
                PipelinePlan plan = DvdAuthorPipeline.ComputePlan(req, resolved, probes, workDir);

                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Filter = "Plan JSON|*.json";
                    sfd.FileName = "plan.json";
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["success"] = true;
                        payload["presetId"] = req.PresetId ?? string.Empty;
                        payload["deterministic"] = req.Deterministic;
                        payload["plan"] = plan;
                        File.WriteAllText(sfd.FileName, JsonUtil.Serialize(payload, true), Encoding.UTF8);
                        AppendLog("Saved plan JSON -> " + sfd.FileName);
                        _lblStatus.Text = "Saved plan JSON: " + Path.GetFileName(sfd.FileName);
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog("Save Plan failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Save Plan JSON Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void AppendLog(string line)
        {
            if (_txtLog.IsDisposed) return;
            _txtLog.AppendText(line + "\r\n");
        }
    }
}
