using System.Windows.Forms;

namespace Re4VitaDub;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool comprobarInicio = args is ["--comprobar-inicio"];
        ApplicationConfiguration.Initialize();
        if (comprobarInicio)
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);

        using var ventana = new InstallerForm();
        if (comprobarInicio)
        {
            ventana.ShowInTaskbar = false;
            ventana.Opacity = 0;
            ventana.Shown += (_, _) => ventana.BeginInvoke((Action)ventana.Close);
        }
        Application.Run(ventana);
    }
}
