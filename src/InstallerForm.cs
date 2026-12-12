using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Re4VitaDub;

public sealed class InstallerForm : Form
{
    private const string PackageName = "RE4-Vita-Doblaje.zip";
    private readonly string backupRoot = Path.Combine(AppContext.BaseDirectory, "Respaldos");

    private readonly TextBox gameBox = CreatePathBox("Carpeta detectada de Resident Evil 4");
    private readonly TextBox packageBox = CreatePathBox("Archivo ZIP del doblaje");
    private readonly Button selectGame = new() { Text = "Elegir &carpeta…" };
    private readonly Button selectPackage = new() { Text = "Elegir &ZIP…" };
    private readonly Button install = new() { Text = "&Instalar doblaje" };
    private readonly Button restore = new() { Text = "&Restaurar respaldo…" };
    private readonly Label driveStatus = new() { AutoSize = true, Text = "Buscando la PS Vita…" };
    private readonly Label actionStatus = new() { AutoSize = true };
    private readonly ProgressBar meter = new() { Visible = false, Width = 130, Style = ProgressBarStyle.Marquee };
    private readonly TextBox log = new()
    {
        AccessibleName = "Registro de la operación",
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        TabStop = true
    };
    private readonly System.Windows.Forms.Timer driveTimer = new() { Interval = 1800 };

    private string? gamePath;
    private string? manualSelection;
    private string? lastBackup;
    private int manualSelectionVersion;
    private bool scanning;
    private bool busy;

    public InstallerForm()
    {
        Text = "Resident Evil 4 · Doblaje para PS Vita";
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 10f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(710, 458);
        MinimumSize = new Size(600, 460);

        bool highContrast = SystemInformation.HighContrast;
        BackColor = highContrast ? SystemColors.Window : Color.FromArgb(245, 247, 251);
        ForeColor = highContrast ? SystemColors.WindowText : Color.FromArgb(21, 37, 57);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9,
            Padding = new Padding(24, 19, 24, 21)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 7; row++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Text = "Doblaje en español",
            Font = new Font(Font.FontFamily, 21f, FontStyle.Bold),
            Margin = Padding.Empty
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Text = "Resident Evil 4 · Port de PS Vita 1.0.2",
            Margin = new Padding(1, 1, 0, 19)
        }, 0, 1);

        layout.Controls.Add(PathRow("PS Vita", gameBox, selectGame), 0, 2);
        driveStatus.Margin = new Padding(0, 3, 0, 11);
        layout.Controls.Add(driveStatus, 0, 3);
        layout.Controls.Add(PathRow("Paquete de doblaje", packageBox, selectPackage), 0, 4);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 13, 0, 10),
            WrapContents = false
        };
        FormatButton(install);
        FormatButton(restore);
        if (!highContrast)
        {
            install.FlatStyle = FlatStyle.Flat;
            install.BackColor = Color.FromArgb(17, 88, 90);
            install.ForeColor = Color.White;
            install.FlatAppearance.BorderSize = 0;
            install.FlatAppearance.MouseOverBackColor = Color.FromArgb(15, 70, 72);
            install.FlatAppearance.MouseDownBackColor = Color.FromArgb(11, 59, 61);
        }
        restore.Margin = new Padding(9, 0, 0, 0);
        actions.Controls.Add(install);
        actions.Controls.Add(restore);
        layout.Controls.Add(actions, 0, 5);

        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Text = "Actividad",
            Margin = new Padding(0, 4, 0, 4)
        }, 0, 6);
        log.Margin = Padding.Empty;
        log.BackColor = SystemColors.Window;
        layout.Controls.Add(log, 0, 7);

        var footer = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 10, 0, 0),
            WrapContents = true
        };
        meter.Margin = new Padding(0, 2, 8, 0);
        actionStatus.Margin = new Padding(0, 0, 0, 0);
        footer.Controls.Add(meter);
        footer.Controls.Add(actionStatus);
        layout.Controls.Add(footer, 0, 8);

        selectGame.Click += ChooseGame;
        selectPackage.Click += ChoosePackage;
        install.Click += async (_, _) => await InstallAsync();
        restore.Click += async (_, _) => await RestoreAsync();
        driveTimer.Tick += async (_, _) => await ScanAsync();
        Shown += async (_, _) =>
        {
            driveTimer.Start();
            await ScanAsync();
        };
        FormClosed += (_, _) => driveTimer.Dispose();

        packageBox.Text = FindPackage() ?? "";
        RefreshButtons();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!busy)
            return;

        e.Cancel = true;
        actionStatus.Text = "Espera a que termine la operación.";
    }

    private static TextBox CreatePathBox(string name) => new()
    {
        AccessibleName = name,
        BackColor = SystemColors.Window,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 3, 8, 0),
        ReadOnly = true
    };

    private static void FormatButton(Button button)
    {
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.MinimumSize = new Size(110, 34);
        button.Padding = new Padding(6, 1, 6, 1);
        button.Margin = Padding.Empty;
    }

    private static TableLayoutPanel PathRow(string label, TextBox pathBox, Button button)
    {
        var fields = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = Padding.Empty
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var caption = new Label
        {
            AutoSize = true,
            Text = label,
            Margin = new Padding(0, 0, 0, 3)
        };
        fields.Controls.Add(caption, 0, 0);
        fields.SetColumnSpan(caption, 2);
        fields.Controls.Add(pathBox, 0, 1);
        FormatButton(button);
        fields.Controls.Add(button, 1, 1);
        return fields;
    }

    private static string? FindPackage()
    {
        string? parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))?.FullName;
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, PackageName),
            Path.Combine(AppContext.BaseDirectory, "paquete-local", PackageName),
            parent is null ? "" : Path.Combine(parent, "paquete-local", PackageName)
        };
        return Array.Find(candidates, File.Exists);
    }

    private void ChooseGame(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Elige la unidad de la Vita o la carpeta RE4GC0001.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (gamePath is not null)
            dialog.SelectedPath = gamePath;
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        string? selected = ResolveIfAvailable(dialog.SelectedPath);
        if (selected is null)
        {
            actionStatus.Text = "Esa carpeta no contiene una instalación reconocible del port.";
            return;
        }

        manualSelection = selected;
        manualSelectionVersion++;
        SelectDrive(selected, "Vita seleccionada manualmente.");
        actionStatus.Text = "";
    }

    private void ChoosePackage(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Selecciona el paquete de doblaje",
            Filter = "Paquete de doblaje (*.zip)|*.zip",
            CheckFileExists = true,
            Multiselect = false
        };
        if (File.Exists(packageBox.Text))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(packageBox.Text);
            dialog.FileName = Path.GetFileName(packageBox.Text);
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        packageBox.Text = dialog.FileName;
        actionStatus.Text = "";
        RefreshButtons();
    }

    private async Task ScanAsync()
    {
        if (scanning || busy || IsDisposed)
            return;

        scanning = true;
        int version = manualSelectionVersion;
        string? chosen = manualSelection;
        try
        {
            string[] found = await Task.Run(() => DetectVita(chosen));
            if (busy || IsDisposed || version != manualSelectionVersion)
                return;

            if (found.Length == 1)
            {
                bool manual = string.Equals(chosen, found[0], StringComparison.OrdinalIgnoreCase);
                SelectDrive(found[0], manual ? "Vita seleccionada manualmente." : "Vita detectada por USB.");
            }
            else if (found.Length > 1)
            {
                SelectDrive(null, "Se encontraron varias instalaciones. Elige la que quieras usar.");
            }
            else
            {
                SelectDrive(null, "Conecta la Vita en modo USB o elige su carpeta.");
            }
        }
        catch (IOException)
        {
            if (!busy && !IsDisposed)
                SelectDrive(null, "Windows no pudo consultar las unidades. Elige la carpeta de la Vita.");
        }
        finally
        {
            scanning = false;
        }
    }

    private static string[] DetectVita(string? manual)
    {
        if (manual is not null && ResolveIfAvailable(manual) is { } chosen)
            return new[] { chosen };

        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is DriveType.Removable or DriveType.Fixed &&
                ResolveIfAvailable(drive.Name) is { } game)
            {
                matches.Add(game);
            }
        }
        var folders = new string[matches.Count];
        matches.CopyTo(folders);
        return folders;
    }

    private static string? ResolveIfAvailable(string selected)
    {
        try
        {
            return InstallerEngine.ResolveGame(selected);
        }
        catch (Exception error) when (
            error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private void SelectDrive(string? path, string status)
    {
        gamePath = path;
        gameBox.Text = path ?? "";
        driveStatus.Text = status;
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        selectGame.Enabled = !busy;
        selectPackage.Enabled = !busy;
        restore.Enabled = !busy && gamePath is not null;
        install.Enabled = !busy && gamePath is not null && !string.IsNullOrWhiteSpace(packageBox.Text);
    }

    private async Task InstallAsync()
    {
        if (gamePath is not string target)
            return;

        string package = packageBox.Text;
        if (!File.Exists(package))
        {
            actionStatus.Text = "El archivo ZIP ya no está disponible. Selecciónalo de nuevo.";
            return;
        }

        await RunAsync("Comprobando archivos. Mantén la Vita conectada.", async progress =>
        {
            InstallResult result = await Task.Run(() =>
                InstallerEngine.Install(target, package, backupRoot, progress));

            if (result.AlreadyInstalled)
                return "Este doblaje ya está instalado.";

            lastBackup = result.BackupFolder;
            AppendLog("Respaldo guardado en " + lastBackup);
            return "Doblaje instalado. Ya puedes expulsar la unidad en Windows.";
        });
    }

    private async Task RestoreAsync()
    {
        if (gamePath is not string target)
            return;

        using var dialog = new FolderBrowserDialog
        {
            Description = "Selecciona la carpeta que contiene el respaldo.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        string preferred = lastBackup ?? backupRoot;
        if (Directory.Exists(preferred))
            dialog.SelectedPath = preferred;
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        string backup = dialog.SelectedPath;
        await RunAsync("Restaurando archivos. Mantén la Vita conectada.", async progress =>
        {
            await Task.Run(() => InstallerEngine.Restore(target, backup, progress));
            return "Respaldo restaurado. Ya puedes expulsar la unidad en Windows.";
        });
    }

    private async Task RunAsync(string status, Func<Action<string>, Task<string>> operation)
    {
        if (busy)
            return;

        busy = true;
        meter.Visible = true;
        log.Clear();
        actionStatus.Text = status;
        RefreshButtons();
        IProgress<string> progress = new Progress<string>(AppendLog);

        try
        {
            actionStatus.Text = await operation(progress.Report);
        }
        catch (Exception error)
        {
            actionStatus.Text = "La operación se detuvo. Revisa la actividad.";
            AppendLog(error.Message);
        }
        finally
        {
            busy = false;
            meter.Visible = false;
            RefreshButtons();
            await ScanAsync();
        }
    }

    private void AppendLog(string message) => log.AppendText(message + Environment.NewLine);
}
