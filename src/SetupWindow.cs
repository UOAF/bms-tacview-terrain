using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

internal sealed class SetupWindow : Form
{
    private static readonly ChartStyle[] Styles = {
        ChartStyle.Adaptive, ChartStyle.AdaptiveBlackAndWhite, ChartStyle.Full,
        ChartStyle.Transparent, ChartStyle.None
    };
    private readonly TextBox bms = new TextBox();
    private readonly TextBox target = new TextBox();
    private readonly ComboBox charts = new ComboBox();
    private readonly Dictionary<string, CheckBox> maps = new Dictionary<string, CheckBox>();
    private readonly CheckBox kotar = new CheckBox { Text = "Korea Tactical Range (KOTAR) overlay", AutoSize = true, Checked = true };
    private readonly Label status = new Label { AutoSize = true, Margin = new Padding(0, 10, 0, 7) };
    private readonly ProgressBar progress = new ProgressBar { Dock = DockStyle.Fill, Height = 12 };
    private readonly Button install = new Button { Text = "Install", Width = 94 };
    private readonly Button close = new Button { Text = "Close", Width = 94 };
    private readonly TableLayoutPanel inputs = OneColumn();
    private bool installing;

    public SetupWindow()
    {
        Text = "Falcon BMS Terrain Setup";
        Font = new Font("Segoe UI", 10F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(690, 600);
        MinimumSize = new Size(630, 550);
        BackColor = SystemColors.Window;
        AcceptButton = install;
        CancelButton = close;

        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(25, 20, 25, 20) };
        var body = OneColumn();
        body.Dock = DockStyle.Top;
        panel.Controls.Add(body);
        Controls.Add(panel);
        body.Controls.Add(new Label {
            Text = "Falcon BMS terrain for Tacview", AutoSize = true,
            Font = new Font("Segoe UI Semibold", 18F), Margin = new Padding(0, 0, 0, 12)
        });
        inputs.Dock = DockStyle.Top;
        body.Controls.Add(inputs);

        bms.Text = BmsInstall.Detect() ?? "";
        target.Text = SetupOptions.DefaultTarget;
        AddPath(inputs, "Falcon BMS directory", bms, SelectBmsDirectory);
        AddPath(inputs, "Tacview data directory", target, SelectTargetDirectory);

        inputs.Controls.Add(Section("Chart style"));
        charts.DropDownStyle = ComboBoxStyle.DropDownList;
        charts.Width = 260;
        charts.Margin = new Padding(0, 0, 0, 6);
        foreach (ChartStyle style in Styles) charts.Items.Add(ChartLabel(style));
        charts.SelectedIndex = 0;
        inputs.Controls.Add(charts);

        inputs.Controls.Add(Section("High-resolution heightmaps"));
        var mapGrid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0), Dock = DockStyle.Top };
        mapGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        mapGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddMap(mapGrid, "KTO", "Korea", 0, 0);
        AddMap(mapGrid, "HTO", "Hellas", 1, 0);
        AddMap(mapGrid, "BTO", "Balkans", 0, 1);
        AddMap(mapGrid, "ITO", "Israel", 1, 1);
        inputs.Controls.Add(mapGrid);
        UpdateSuggestedMaps();
        inputs.Controls.Add(new Label {
            Text = "32 GB of RAM is recommended when all four heightmaps are active.",
            AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 3, 0, 8)
        });
        kotar.Margin = new Padding(0, 4, 0, 4);
        inputs.Controls.Add(kotar);

        body.Controls.Add(new Label {
            Text = "Close Tacview before installing. Replaced files are backed up.",
            AutoSize = true, Margin = new Padding(0, 11, 0, 0)
        });
        body.Controls.Add(status);
        status.Text = bms.Text.Length == 0
            ? "Falcon BMS was not detected. You can browse for it or select components manually."
            : "Select the components you want to install.";
        body.Controls.Add(progress);

        var buttons = new FlowLayoutPanel {
            AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Top, Margin = new Padding(0, 12, 0, 0)
        };
        close.Click += (sender, args) => Close();
        install.Click += InstallClicked;
        buttons.Controls.Add(close);
        buttons.Controls.Add(install);
        body.Controls.Add(buttons);
        FormClosing += (sender, args) => { if (installing) args.Cancel = true; };
    }

    private static TableLayoutPanel OneColumn()
    {
        var panel = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = new Padding(0) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return panel;
    }

    private static Label Section(string name)
    {
        return new Label {
            Text = name, AutoSize = true, Font = new Font("Segoe UI Semibold", 10F),
            Margin = new Padding(0, 10, 0, 4)
        };
    }

    private static void AddPath(TableLayoutPanel parent, string title, TextBox value, Action onBrowse)
    {
        parent.Controls.Add(Section(title));
        var row = new TableLayoutPanel {
            AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, Margin = new Padding(0)
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        value.Margin = new Padding(0, 0, 8, 0);
        row.Controls.Add(value, 0, 0);
        var browse = new Button { Text = "Browse…", AutoSize = true, Margin = new Padding(0) };
        browse.Click += (sender, args) => onBrowse();
        row.Controls.Add(browse, 1, 0);
        parent.Controls.Add(row);
    }

    private void AddMap(TableLayoutPanel grid, string code, string label, int column, int row)
    {
        var box = new CheckBox { Text = label, AutoSize = true, Margin = new Padding(0, 2, 8, 2) };
        maps.Add(code, box);
        grid.Controls.Add(box, column, row);
    }

    private void UpdateSuggestedMaps()
    {
        var suggested = new HashSet<string>(BmsInstall.DetectTheaters(bms.Text.Trim()));
        foreach (var map in maps) map.Value.Checked = suggested.Contains(map.Key);
    }

    private void SelectBmsDirectory()
    {
        if (Browse(bms, "Select the Falcon BMS installation", false))
        {
            if (BmsInstall.IsValid(bms.Text))
            {
                UpdateSuggestedMaps();
                status.Text = "Preselected heightmaps for the theaters found in this BMS installation.";
            }
            else
                status.Text = "Choose the Falcon BMS folder containing Bin and Data, or leave it blank.";
        }
    }

    private void SelectTargetDirectory()
    {
        Browse(target, "Select the Tacview data directory", true);
    }

    private bool Browse(TextBox input, string title, bool allowNewFolder)
    {
        using (var picker = new FolderBrowserDialog { Description = title, ShowNewFolderButton = allowNewFolder })
        {
            if (System.IO.Directory.Exists(input.Text)) picker.SelectedPath = input.Text;
            if (picker.ShowDialog(this) != DialogResult.OK) return false;
            input.Text = picker.SelectedPath;
            return true;
        }
    }

    internal static string ChartLabel(ChartStyle style)
    {
        switch (style)
        {
            case ChartStyle.Full: return "Full";
            case ChartStyle.Transparent: return "Transparent";
            case ChartStyle.Adaptive: return "Adaptive color";
            case ChartStyle.AdaptiveBlackAndWhite: return "Adaptive black and white";
            default: return "Skip charts";
        }
    }

    private async void InstallClicked(object sender, EventArgs args)
    {
        var options = new SetupOptions {
            BmsDirectory = bms.Text.Trim(), Target = target.Text, Charts = Styles[charts.SelectedIndex], Kotar = kotar.Checked
        };
        foreach (var map in maps)
            if (map.Value.Checked) options.Heightmaps.Add(map.Key);
        try
        {
            options.Validate();
        }
        catch (Exception error)
        {
            MessageBox.Show(this, Program.ErrorMessage(error), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        installing = true;
        install.Enabled = close.Enabled = inputs.Enabled = false;
        status.Text = "Checking the selected components…";
        progress.Style = ProgressBarStyle.Marquee;
        try
        {
            IProgress<string> updates = new Progress<string>(message => status.Text = message);
            await Task.Run(() => Installer.Run(options, updates.Report));
            status.Text = "Installed. In Tacview, select Options → Terrain → Falcon BMS.";
            progress.Style = ProgressBarStyle.Continuous;
            progress.Value = 100;
        }
        catch (Exception error)
        {
            MessageBox.Show(this, Program.ErrorMessage(error), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            status.Text = "Installation failed. Review the message and try again.";
            progress.Style = ProgressBarStyle.Continuous;
            progress.Value = 0;
        }
        finally
        {
            installing = false;
            close.Enabled = true;
            install.Enabled = inputs.Enabled = progress.Value != 100;
        }
    }
}
