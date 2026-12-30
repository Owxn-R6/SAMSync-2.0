using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Sync.ServiceMonitor;

namespace Sync.ServiceMonitor.Configurator;

public sealed class ConfiguratorForm : Form
{
    private readonly string _configPath;
    private readonly ISecretProtector _protector = new WindowsDpapiSecretProtector();
    private readonly List<DiscoveredService> _discoveredServices = [];
    private readonly HashSet<string> _selectedServices = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FolderWatchOptions> _folders = [];
    private MonitorOptions _options = new();

    private readonly Label _serviceStatusLabel = new() { AutoSize = true };
    private readonly Button _startServiceBtn = new() { Text = "Start", AutoSize = true };
    private readonly Button _stopServiceBtn = new() { Text = "Stop", AutoSize = true };

    private readonly TextBox _syncUrlBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _clientIdBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _clientSecretBox = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly CheckBox _allowHttpCheck = new() { Text = "Allow insecure http:// (development only)", AutoSize = true };
    private readonly ComboBox _purposeCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _serverNameBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _serverIdBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _accountIdBox = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown _intervalNumeric = new() { Minimum = 10, Maximum = 86400, Value = 300, Width = 120 };
    private readonly Label _secretHintLabel = new() { AutoSize = true, ForeColor = Color.DimGray };

    private readonly TextBox _serviceFilterBox = new() { PlaceholderText = "Search service name or display name...", Width = 280 };
    private readonly CheckBox _snowOnlyCheck = new() { Text = "Snow & SQL services only", AutoSize = true };
    private readonly ListView _servicesList = new() { Dock = DockStyle.Fill, CheckBoxes = true, FullRowSelect = true, View = View.Details, GridLines = true };
    private readonly TextBox _manualServiceBox = new() { PlaceholderText = "Add service name manually...", Width = 240 };
    private bool _populatingServices;

    private readonly ListView _foldersList = new() { Dock = DockStyle.Fill, FullRowSelect = true, View = View.Details, GridLines = true };
    private readonly TextBox _manualFolderBox = new() { PlaceholderText = @"e.g. C:\ProgramData\SnowSoftware\Inventory\Server\Incoming", Dock = DockStyle.Fill };
    private readonly CheckBox _manualFolderErrorCheck = new() { Text = "Error folder", AutoSize = true };

    private readonly CheckBox _enableDbCheck = new() { Text = "Enable optional SQL Server database probe", AutoSize = true };
    private readonly TextBox _sqlServerBox = new() { Dock = DockStyle.Fill, PlaceholderText = "e.g. localhost or SERVER\\INSTANCE" };
    private readonly CheckBox _sqlIntegratedCheck = new() { Text = "Use Windows Integrated Security", AutoSize = true, Checked = true };
    private readonly TextBox _sqlUserBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _sqlPasswordBox = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly TextBox _sqlConnStringBox = new() { Dock = DockStyle.Fill, Multiline = true, Height = 64, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox _sqlDatabasesBox = new() { Dock = DockStyle.Fill, PlaceholderText = "SnowLicenseManager, SnowInventory" };
    private readonly NumericUpDown _sqlTimeoutNumeric = new() { Minimum = 1, Maximum = 30, Value = 5, Width = 80 };
    private readonly Label _dbTestResultLabel = new() { AutoSize = true, MaximumSize = new Size(680, 0) };

    private readonly Label _footerStatusLabel = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
    private readonly Button _testHeartbeatBtn = new() { Text = "Test Connection && Send Heartbeat", AutoSize = true };
    private readonly Button _saveBtn = new() { Text = "Save Configuration", AutoSize = true };
    private readonly Button _saveRestartBtn = new() { Text = "Save && Restart Service", AutoSize = true };

    public ConfiguratorForm(string configPath)
    {
        _configPath = configPath;
        Text = "Sync Service Monitor Configurator";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(920, 680);
        MinimumSize = new Size(800, 600);

        BuildLayout();
        LoadExistingConfig();
        RefreshInstalledServices();
        RefreshFoldersList();
        RefreshServiceStatus();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 1,
            Padding = new Padding(10)
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        // Header toolbar
        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        var importBtn = new Button { Text = "Import setup file...", AutoSize = true };
        importBtn.Click += (_, _) => ImportSetupFile();
        _startServiceBtn.Click += (_, _) => RunServiceAction(() => WindowsServiceCatalog.StartService(), "Started");
        _stopServiceBtn.Click += (_, _) => RunServiceAction(() => WindowsServiceCatalog.StopService(), "Stopped");
        var refreshSvcStatusBtn = new Button { Text = "Refresh Status", AutoSize = true };
        refreshSvcStatusBtn.Click += (_, _) => RefreshServiceStatus();

        header.Controls.Add(importBtn);
        header.Controls.Add(new Label { Text = "Config:", AutoSize = true, Margin = new Padding(12, 7, 2, 0), ForeColor = Color.DimGray });
        header.Controls.Add(new Label { Text = _configPath, AutoSize = true, Margin = new Padding(0, 7, 12, 0), ForeColor = Color.DimGray });
        header.Controls.Add(_serviceStatusLabel);
        header.Controls.Add(_startServiceBtn);
        header.Controls.Add(_stopServiceBtn);
        header.Controls.Add(refreshSvcStatusBtn);
        root.Controls.Add(header, 0, 0);

        // Tabs
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildConnectionTab());
        tabs.TabPages.Add(BuildServicesTab());
        tabs.TabPages.Add(BuildFoldersTab());
        tabs.TabPages.Add(BuildDatabaseTab());
        root.Controls.Add(tabs, 0, 1);

        // Footer bar
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _footerStatusLabel.Margin = new Padding(0, 6, 8, 0);
        footer.Controls.Add(_footerStatusLabel, 0, 0);

        var actions = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        _testHeartbeatBtn.Click += async (_, _) => await TestAndSendHeartbeatAsync();
        _saveBtn.Click += (_, _) => SaveOnly();
        _saveRestartBtn.Click += (_, _) => SaveAndRestart();
        actions.Controls.Add(_testHeartbeatBtn);
        actions.Controls.Add(_saveBtn);
        actions.Controls.Add(_saveRestartBtn);
        footer.Controls.Add(actions, 1, 0);
        root.Controls.Add(footer, 0, 2);
    }

    private TabPage BuildConnectionTab()
    {
        var page = new TabPage("Sync Connection & Role") { Padding = new Padding(12) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        AddRow(grid, ref row, "Sync Base URL:", _syncUrlBox);
        AddRow(grid, ref row, "", _allowHttpCheck);
        AddRow(grid, ref row, "API Client ID:", _clientIdBox);
        AddRow(grid, ref row, "API Client Secret:", _clientSecretBox);
        AddRow(grid, ref row, "", _secretHintLabel);

        foreach (var purpose in ServerRolePresets.AllPurposes)
        {
            _purposeCombo.Items.Add(purpose);
        }
        var rolePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
        rolePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rolePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var applyDefaultsBtn = new Button { Text = "Apply Role Defaults", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
        applyDefaultsBtn.Click += (_, _) => ApplyRoleDefaults();
        rolePanel.Controls.Add(_purposeCombo, 0, 0);
        rolePanel.Controls.Add(applyDefaultsBtn, 1, 0);
        AddRow(grid, ref row, "Server Type (Purpose):", rolePanel);

        AddRow(grid, ref row, "Server Name:", _serverNameBox);
        AddRow(grid, ref row, "Server ID (Dedicated or SPE):", _serverIdBox);
        AddRow(grid, ref row, "Account ID (optional for SPE):", _accountIdBox);
        AddRow(grid, ref row, "Heartbeat Interval (seconds):", _intervalNumeric);

        var note = new Label
        {
            Text = "Tip: in Sync, open the server in Estate health and make a monitor setup file, then choose \'Import setup file\' above. It fills in everything on this tab. Secrets are encrypted on this server.",
            AutoSize = true,
            MaximumSize = new Size(820, 0),
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 14, 0, 0)
        };
        AddRow(grid, ref row, "", note);

        page.Controls.Add(grid);
        return page;
    }

    private TabPage BuildServicesTab()
    {
        var page = new TabPage("Windows Services") { Padding = new Padding(12) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 0, 0, 6) };
        _serviceFilterBox.TextChanged += (_, _) => PopulateServicesList();
        _snowOnlyCheck.CheckedChanged += (_, _) => PopulateServicesList();
        var refreshBtn = new Button { Text = "Refresh Local Services", AutoSize = true };
        refreshBtn.Click += (_, _) => RefreshInstalledServices();
        toolbar.Controls.Add(_serviceFilterBox);
        toolbar.Controls.Add(_snowOnlyCheck);
        toolbar.Controls.Add(refreshBtn);
        layout.Controls.Add(toolbar, 0, 0);

        _servicesList.Columns.Add("Service Name", 260);
        _servicesList.Columns.Add("Display Name", 430);
        _servicesList.Columns.Add("Status", 120);
        _servicesList.ItemChecked += (_, e) =>
        {
            if (_populatingServices) return;
            if (e.Item.Checked) _selectedServices.Add(e.Item.Text);
            else _selectedServices.Remove(e.Item.Text);
        };
        layout.Controls.Add(_servicesList, 0, 1);

        var addRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        var addSvcBtn = new Button { Text = "Add Manual Service", AutoSize = true };
        addSvcBtn.Click += (_, _) =>
        {
            var name = _manualServiceBox.Text.Trim();
            if (string.IsNullOrEmpty(name)) return;
            _selectedServices.Add(name);
            _manualServiceBox.Clear();
            PopulateServicesList();
        };
        addRow.Controls.Add(_manualServiceBox);
        addRow.Controls.Add(addSvcBtn);
        layout.Controls.Add(addRow, 0, 2);

        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildFoldersTab()
    {
        var page = new TabPage("Watched Folders") { Padding = new Padding(12) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 0, 0, 6) };
        var browseBtn = new Button { Text = "Browse Folder...", AutoSize = true };
        browseBtn.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Select a queue or error folder to monitor" };
            if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
            {
                AddFolder(dlg.SelectedPath, _manualFolderErrorCheck.Checked);
            }
        };
        var toggleBtn = new Button { Text = "Toggle Queue / Error", AutoSize = true };
        toggleBtn.Click += (_, _) =>
        {
            if (_foldersList.SelectedIndices.Count == 0) return;
            var idx = _foldersList.SelectedIndices[0];
            _folders[idx].IsErrorFolder = !_folders[idx].IsErrorFolder;
            RefreshFoldersList();
        };
        var removeBtn = new Button { Text = "Remove Selected", AutoSize = true };
        removeBtn.Click += (_, _) =>
        {
            if (_foldersList.SelectedIndices.Count == 0) return;
            _folders.RemoveAt(_foldersList.SelectedIndices[0]);
            RefreshFoldersList();
        };
        var refreshBtn = new Button { Text = "Refresh Counts", AutoSize = true };
        refreshBtn.Click += (_, _) => RefreshFoldersList();
        actions.Controls.Add(browseBtn);
        actions.Controls.Add(toggleBtn);
        actions.Controls.Add(removeBtn);
        actions.Controls.Add(refreshBtn);
        layout.Controls.Add(actions, 0, 0);

        _foldersList.Columns.Add("Folder Path", 490);
        _foldersList.Columns.Add("Type", 120);
        _foldersList.Columns.Add("Live Preview", 200);
        layout.Controls.Add(_foldersList, 0, 1);

        var manualBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        manualBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        manualBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        manualBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var addPathBtn = new Button { Text = "Add Path", AutoSize = true };
        addPathBtn.Click += (_, _) =>
        {
            var path = _manualFolderBox.Text.Trim();
            if (string.IsNullOrEmpty(path)) return;
            AddFolder(path, _manualFolderErrorCheck.Checked);
            _manualFolderBox.Clear();
        };
        manualBar.Controls.Add(_manualFolderBox, 0, 0);
        manualBar.Controls.Add(_manualFolderErrorCheck, 1, 0);
        manualBar.Controls.Add(addPathBtn, 2, 0);
        layout.Controls.Add(manualBar, 0, 2);

        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildDatabaseTab()
    {
        var page = new TabPage("Database Probe") { Padding = new Padding(12) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        _enableDbCheck.CheckedChanged += (_, _) => UpdateDbEnabledState();
        _sqlIntegratedCheck.CheckedChanged += (_, _) => UpdateDbEnabledState();
        var buildConnBtn = new Button { Text = "Build Connection String", AutoSize = true };
        buildConnBtn.Click += (_, _) => BuildConnectionStringFromFields();
        var testDbBtn = new Button { Text = "Test SQL Probe", AutoSize = true };
        testDbBtn.Click += async (_, _) => await TestDatabaseProbeAsync();

        AddRow(grid, ref row, "", _enableDbCheck);
        AddRow(grid, ref row, "SQL Server / Instance:", _sqlServerBox);
        AddRow(grid, ref row, "", _sqlIntegratedCheck);
        AddRow(grid, ref row, "SQL Username:", _sqlUserBox);
        AddRow(grid, ref row, "SQL Password:", _sqlPasswordBox);
        AddRow(grid, ref row, "", buildConnBtn);
        AddRow(grid, ref row, "Connection String:", _sqlConnStringBox);
        AddRow(grid, ref row, "Databases (CSV):", _sqlDatabasesBox);
        AddRow(grid, ref row, "Timeout (seconds):", _sqlTimeoutNumeric);
        AddRow(grid, ref row, "", testDbBtn);
        AddRow(grid, ref row, "Probe Result:", _dbTestResultLabel);

        page.Controls.Add(grid);
        UpdateDbEnabledState();
        return page;
    }

    private void LoadExistingConfig()
    {
        try
        {
            _options = File.Exists(_configPath)
                ? MonitorConfigStore.Load(_configPath, _protector)
                : new MonitorOptions { ServerName = Environment.MachineName, Purpose = "SLM", IntervalSeconds = 300 };
        }
        catch (Exception ex)
        {
            _options = new MonitorOptions { ServerName = Environment.MachineName, Purpose = "SLM", IntervalSeconds = 300 };
            SetStatus($"Warning: could not read existing config ({ex.Message}).", isError: true);
        }

        ApplyOptionsToUi(_options);
    }

    private void ApplyOptionsToUi(MonitorOptions opts)
    {
        _syncUrlBox.Text = opts.SyncBaseUrl;
        _allowHttpCheck.Checked = opts.AllowInsecureHttpForDev;
        _clientIdBox.Text = opts.ClientId;
        _clientSecretBox.Text = string.Empty;
        _secretHintLabel.Text = string.IsNullOrWhiteSpace(opts.ClientSecret)
            ? "No secret saved yet."
            : "A secret is currently stored (encrypted). Leave blank to keep it unchanged.";
        _serverNameBox.Text = string.IsNullOrWhiteSpace(opts.ServerName) ? Environment.MachineName : opts.ServerName;
        _serverIdBox.Text = opts.ServerId ?? string.Empty;
        _accountIdBox.Text = opts.AccountId ?? string.Empty;
        _intervalNumeric.Value = Math.Clamp(opts.IntervalSeconds <= 0 ? 300 : opts.IntervalSeconds, 10, 86400);

        var matchedPurpose = ServerRolePresets.AllPurposes.FirstOrDefault(p => string.Equals(p, opts.Purpose, StringComparison.OrdinalIgnoreCase)) ?? "SLM";
        _purposeCombo.SelectedItem = matchedPurpose;

        _selectedServices.Clear();
        foreach (var s in opts.Services ?? [])
        {
            if (!string.IsNullOrWhiteSpace(s)) _selectedServices.Add(s.Trim());
        }

        _folders.Clear();
        foreach (var f in opts.Folders ?? [])
        {
            if (!string.IsNullOrWhiteSpace(f.Path))
            {
                _folders.Add(new FolderWatchOptions { Path = f.Path.Trim(), IsErrorFolder = f.IsErrorFolder });
            }
        }

        _enableDbCheck.Checked = opts.Database is not null && !string.IsNullOrWhiteSpace(opts.Database.ConnectionString);
        _sqlConnStringBox.Text = opts.Database?.ConnectionString ?? string.Empty;
        _sqlDatabasesBox.Text = opts.Database is null ? "SnowLicenseManager, SnowInventory" : string.Join(", ", opts.Database.Databases ?? []);
        _sqlTimeoutNumeric.Value = Math.Clamp(opts.Database?.TimeoutSeconds ?? 5, 1, 30);
        UpdateDbEnabledState();
        PopulateServicesList();
        RefreshFoldersList();
    }

    private MonitorOptions ReadOptionsFromUi()
    {
        var secret = string.IsNullOrEmpty(_clientSecretBox.Text) ? _options.ClientSecret : _clientSecretBox.Text.Trim();
        var databases = _sqlDatabasesBox.Text
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new MonitorOptions
        {
            SettingsRevision = _options.SettingsRevision,
            SyncBaseUrl = _syncUrlBox.Text.Trim(),
            AllowInsecureHttpForDev = _allowHttpCheck.Checked,
            ClientId = _clientIdBox.Text.Trim(),
            ClientSecret = secret,
            ServerName = string.IsNullOrWhiteSpace(_serverNameBox.Text) ? Environment.MachineName : _serverNameBox.Text.Trim(),
            ServerId = string.IsNullOrWhiteSpace(_serverIdBox.Text) ? null : _serverIdBox.Text.Trim(),
            AccountId = string.IsNullOrWhiteSpace(_accountIdBox.Text) ? null : _accountIdBox.Text.Trim(),
            Purpose = _purposeCombo.SelectedItem?.ToString() ?? "SLM",
            IntervalSeconds = (int)_intervalNumeric.Value,
            Services = _selectedServices.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            Folders = _folders.Select(f => new FolderWatchOptions { Path = f.Path, IsErrorFolder = f.IsErrorFolder }).ToArray(),
            Database = _enableDbCheck.Checked && !string.IsNullOrWhiteSpace(_sqlConnStringBox.Text)
                ? new DatabaseProbeOptions
                {
                    ConnectionString = _sqlConnStringBox.Text.Trim(),
                    Databases = databases,
                    TimeoutSeconds = (int)_sqlTimeoutNumeric.Value
                }
                : null
        };
    }

    private void ImportSetupFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Import setup file from Sync",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var current = ReadOptionsFromUi();
            var imported = MonitorConfigStore.ImportSetupBundle(File.ReadAllText(dlg.FileName), current);
            _options = imported;
            ApplyOptionsToUi(imported);
            SetStatus($"Imported setup for {imported.ServerName} ({imported.Purpose}). Choose Save and restart to use it, then delete the file.", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not import config file: {ex.Message}", isError: true);
        }
    }

    private void ApplyRoleDefaults()
    {
        var purpose = _purposeCombo.SelectedItem?.ToString() ?? "SLM";
        var preset = ServerRolePresets.GetPreset(purpose);
        _selectedServices.Clear();
        foreach (var s in ServerRolePresets.ResolvePresetServices(purpose, _discoveredServices))
        {
            _selectedServices.Add(s);
        }

        _folders.Clear();
        _folders.AddRange(ServerRolePresets.CloneDefaultFolders(purpose));

        if (preset.EnableDatabaseProbeByDefault)
        {
            _enableDbCheck.Checked = true;
            if (string.IsNullOrWhiteSpace(_sqlDatabasesBox.Text))
            {
                _sqlDatabasesBox.Text = string.Join(", ", preset.DefaultDatabases);
            }
        }

        PopulateServicesList();
        RefreshFoldersList();
        SetStatus($"Applied recommended defaults for {purpose}.", isError: false);
    }

    private void RefreshInstalledServices()
    {
        _discoveredServices.Clear();
        _discoveredServices.AddRange(WindowsServiceCatalog.ListInstalledServices());
        PopulateServicesList();
    }

    private void PopulateServicesList()
    {
        _populatingServices = true;
        try
        {
            _servicesList.BeginUpdate();
            _servicesList.Items.Clear();

            var filter = _serviceFilterBox.Text.Trim();
            var snowOnly = _snowOnlyCheck.Checked;
            var knownNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var svc in _discoveredServices)
            {
                knownNames.Add(svc.ServiceName);
                var matchesFilter = string.IsNullOrEmpty(filter)
                    || svc.ServiceName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || svc.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase);
                if (!matchesFilter) continue;
                if (snowOnly && !svc.IsSnowOrSqlRelated && !_selectedServices.Contains(svc.ServiceName)) continue;

                var item = new ListViewItem(svc.ServiceName)
                {
                    Checked = _selectedServices.Contains(svc.ServiceName)
                };
                item.SubItems.Add(svc.DisplayName);
                item.SubItems.Add(svc.Status);
                _servicesList.Items.Add(item);
            }

            foreach (var manual in _selectedServices.Where(s => !knownNames.Contains(s)).OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(filter) && !manual.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                var item = new ListViewItem(manual) { Checked = true };
                item.SubItems.Add("(Configured / not currently installed locally)");
                item.SubItems.Add("NotFound");
                _servicesList.Items.Add(item);
            }
        }
        finally
        {
            _servicesList.EndUpdate();
            _populatingServices = false;
        }
    }

    private void AddFolder(string path, bool isError)
    {
        var trimmed = path.Trim();
        if (_folders.Any(f => string.Equals(f.Path, trimmed, StringComparison.OrdinalIgnoreCase))) return;
        _folders.Add(new FolderWatchOptions { Path = trimmed, IsErrorFolder = isError });
        RefreshFoldersList();
    }

    private void RefreshFoldersList()
    {
        var probe = new FolderQueueProbe();
        var statuses = probe.Probe(_folders, DateTimeOffset.UtcNow);
        _foldersList.BeginUpdate();
        try
        {
            _foldersList.Items.Clear();
            for (var i = 0; i < _folders.Count; i++)
            {
                var f = _folders[i];
                var preview = i < statuses.Count
                    ? (Directory.Exists(f.Path) ? $"{statuses[i].FileCount} files ({statuses[i].Status})" : "Folder missing (Red)")
                    : "—";
                var item = new ListViewItem(f.Path);
                item.SubItems.Add(f.IsErrorFolder ? "Error folder" : "Incoming queue");
                item.SubItems.Add(preview);
                _foldersList.Items.Add(item);
            }
        }
        finally
        {
            _foldersList.EndUpdate();
        }
    }

    private void UpdateDbEnabledState()
    {
        var enabled = _enableDbCheck.Checked;
        _sqlServerBox.Enabled = enabled;
        _sqlIntegratedCheck.Enabled = enabled;
        _sqlUserBox.Enabled = enabled && !_sqlIntegratedCheck.Checked;
        _sqlPasswordBox.Enabled = enabled && !_sqlIntegratedCheck.Checked;
        _sqlConnStringBox.Enabled = enabled;
        _sqlDatabasesBox.Enabled = enabled;
        _sqlTimeoutNumeric.Enabled = enabled;
    }

    private void BuildConnectionStringFromFields()
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = string.IsNullOrWhiteSpace(_sqlServerBox.Text) ? "localhost" : _sqlServerBox.Text.Trim(),
            Encrypt = true,
            TrustServerCertificate = false,
            IntegratedSecurity = _sqlIntegratedCheck.Checked
        };
        if (!_sqlIntegratedCheck.Checked)
        {
            builder.UserID = _sqlUserBox.Text.Trim();
            builder.Password = _sqlPasswordBox.Text;
        }
        _sqlConnStringBox.Text = builder.ConnectionString;
    }

    private async Task TestDatabaseProbeAsync()
    {
        var opts = ReadOptionsFromUi();
        if (opts.Database is null || string.IsNullOrWhiteSpace(opts.Database.ConnectionString))
        {
            _dbTestResultLabel.Text = "Enable the probe and provide a connection string first.";
            _dbTestResultLabel.ForeColor = Color.Firebrick;
            return;
        }

        _dbTestResultLabel.Text = "Testing SQL connection...";
        _dbTestResultLabel.ForeColor = Color.DimGray;
        var res = await new SqlDatabaseProbe().ProbeAsync(opts.Database, CancellationToken.None);
        if (res is null)
        {
            _dbTestResultLabel.Text = "Probe disabled.";
            return;
        }

        if (res.Reachable)
        {
            var dbSummary = string.Join(", ", res.Databases.Select(d => $"{d.Name}={d.State}"));
            _dbTestResultLabel.Text = $"[{res.Status}] Connected in {res.LatencyMs} ms. {dbSummary}";
            _dbTestResultLabel.ForeColor = res.Status == "Green" ? Color.DarkGreen : Color.DarkOrange;
        }
        else
        {
            _dbTestResultLabel.Text = $"[Red] {res.Error}";
            _dbTestResultLabel.ForeColor = Color.Firebrick;
        }
    }

    private async Task TestAndSendHeartbeatAsync()
    {
        var opts = ReadOptionsFromUi();
        if (!opts.IsConfigured(out var reason))
        {
            SetStatus($"Cannot send heartbeat: {reason}", isError: true);
            return;
        }

        _testHeartbeatBtn.Enabled = false;
        SetStatus("Running local probes and sending heartbeat to Sync...", isError: false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var host = await new HostMetricsProbe().ProbeAsync(CancellationToken.None);
            var services = new WindowsServiceProbe().Probe(opts.Services);
            var folders = new FolderQueueProbe().Probe(opts.Folders, now);
            var db = await new SqlDatabaseProbe().ProbeAsync(opts.Database, CancellationToken.None);

            var payload = new HeartbeatPayload(
                ServerId: opts.ServerId,
                AccountId: opts.AccountId,
                ServerName: opts.ServerName,
                Purpose: opts.Purpose,
                OperatingSystem: host.OperatingSystem,
                CpuUsagePercent: host.CpuUsagePercent,
                RamUsageGb: host.RamUsageGb,
                RamTotalGb: host.RamTotalGb,
                Drives: host.Drives,
                Services: services,
                Folders: folders,
                Database: db,
                CheckedAt: now);
            // The form may hold unsaved edits, and the service may have taken new settings since it was opened
            var saved = File.Exists(_configPath) ? MonitorConfigStore.Load(_configPath, _protector) : opts;
            // Same build as the service
            payload = payload.Reporting(typeof(HeartbeatPayload).Assembly.GetName().Version!.ToString(3), saved);

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var client = new HeartbeatClient(http, Options.Create(opts));
            await client.SendHeartbeatAsync(payload, CancellationToken.None);
            SetStatus($"Heartbeat succeeded for {opts.ServerName}: CPU {host.CpuUsagePercent}%, {services.Count} service(s), {folders.Count} folder(s).", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Heartbeat failed: {ex.Message}", isError: true);
        }
        finally
        {
            _testHeartbeatBtn.Enabled = true;
        }
    }

    private bool SaveOnly()
    {
        try
        {
            var opts = ReadOptionsFromUi();
            MonitorConfigStore.Save(_configPath, opts, _protector);
            _options = opts;
            _clientSecretBox.Text = string.Empty;
            _secretHintLabel.Text = string.IsNullOrWhiteSpace(opts.ClientSecret)
                ? "No secret saved yet."
                : "A secret is currently stored (encrypted). Leave blank to keep it unchanged.";
            SetStatus($"Saved encrypted configuration to {_configPath}.", isError: false);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to save configuration: {ex.Message}", isError: true);
            return false;
        }
    }

    private void SaveAndRestart()
    {
        if (!SaveOnly()) return;
        RunServiceAction(() => WindowsServiceCatalog.RestartService(), "Restarted");
    }

    private void RunServiceAction(Action action, string verb)
    {
        try
        {
            action();
            RefreshServiceStatus();
            SetStatus($"{verb} {WindowsServiceCatalog.MonitorServiceName} successfully.", isError: false);
        }
        catch (Exception ex)
        {
            RefreshServiceStatus();
            SetStatus($"Service action failed: {ex.Message}", isError: true);
        }
    }

    private void RefreshServiceStatus()
    {
        var status = WindowsServiceCatalog.GetServiceStatus();
        _serviceStatusLabel.Text = $"Service: {status}";
        _serviceStatusLabel.ForeColor = status == "Running" ? Color.DarkGreen
            : status is "Stopped" or "NotInstalled" ? Color.Firebrick
            : Color.DimGray;
        var installed = status is not "NotInstalled" and not "Unavailable";
        _startServiceBtn.Enabled = installed && status != "Running";
        _stopServiceBtn.Enabled = installed && status == "Running";
    }

    private void SetStatus(string message, bool isError)
    {
        _footerStatusLabel.Text = message;
        _footerStatusLabel.ForeColor = isError ? Color.Firebrick : Color.DarkGreen;
    }

    private static void AddRow(TableLayoutPanel grid, ref int row, string label, Control control)
    {
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (!string.IsNullOrEmpty(label))
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, row);
        }
        control.Margin = new Padding(0, 3, 0, 3);
        grid.Controls.Add(control, 1, row);
        row++;
    }
}
