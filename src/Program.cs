using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace InstallNest
{
    public static class Program
    {
        /// <summary>Modo simulación: datos de ejemplo, nunca instala nada real.</summary>
        public static bool Simulate { get; private set; }

        /// <summary>Ruta del registro de errores (%AppData%\InstallNest\error.log).</summary>
        public static string ErrorLogPath
        {
            get
            {
                try
                {
                    string dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "InstallNest");
                    Directory.CreateDirectory(dir);
                    return Path.Combine(dir, "error.log");
                }
                catch { return Path.Combine(Path.GetTempPath(), "InstallNest-error.log"); }
            }
        }

        /// <summary>
        /// Registra un error sin lanzar nunca: si algo falla, la app debe
        /// seguir abierta y dejar rastro legible, no cerrarse en silencio.
        /// </summary>
        public static void LogError(string context, Exception ex)
        {
            try
            {
                // ToString() incluye tipo, mensaje, pila y excepciones
                // internas encadenadas (p. ej. el StaticResourceHolder de
                // una versión anterior escondía la clave que faltaba en la interna).
                string detail = ex == null ? "(sin detalle)" : ex.ToString();
                for (Exception inner = ex == null ? null : ex.InnerException;
                     inner != null; inner = inner.InnerException)
                    detail += Environment.NewLine + "  Interna: "
                        + inner.GetType().FullName + ": " + inner.Message;
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] "
                    + context + ": " + detail + Environment.NewLine;
                File.AppendAllText(ErrorLogPath, line, new UTF8Encoding(false));
            }
            catch
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(Path.GetTempPath(), "InstallNest-error.log"),
                        context + ": " + ex + Environment.NewLine);
                }
                catch { }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        /// <summary>
        /// PerMonitorV2 también por código, antes de crear la ventana: junto
        /// con el manifiesto y el TargetFramework 4.8 evita que Windows
        /// escale la app como bitmap borroso en monitores con escala alta.
        /// </summary>
        private static void EnablePerMonitorDpiAwareness()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch { }
            try { SetProcessDpiAwareness(2); } catch { } // PROCESS_PER_MONITOR_DPI_AWARE
        }

        [STAThread]
        public static int Main(string[] args)
        {
            // Red de seguridad global: ningún error de fondo debe tumbar la app.
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                LogError("UnhandledException", e.ExceptionObject as Exception);
            };
            TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
            {
                LogError("UnobservedTaskException", e.Exception);
                e.SetObserved();
            };
            foreach (string a in args)
            {
                if (string.Equals(a, "--simulate", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "/simulate", StringComparison.OrdinalIgnoreCase))
                    Simulate = true;
            }
            string env = Environment.GetEnvironmentVariable("INSTALLNEST_SIMULATE");
            if (!string.IsNullOrWhiteSpace(env) && env.Trim() != "0")
                Simulate = true;

            EnablePerMonitorDpiAwareness();
            Updater.CleanupOldVersion();
            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exe))
                    System.IO.File.Delete(exe + ":Zone.Identifier");
            }
            catch { }
            try
            {
                var application = new Application();
                application.ShutdownMode = ShutdownMode.OnMainWindowClose;
                application.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    LogError("DispatcherUnhandledException", e.Exception);
                    try
                    {
                        MessageBox.Show(
                            L.T("InstallNest encontró un problema, pero seguirá abierto.\n\n",
                                "InstallNest ran into a problem, but it will stay open.\n\n")
                            + e.Exception.Message
                            + L.T("\n\nDetalle guardado en:\n", "\n\nDetails saved to:\n")
                            + ErrorLogPath,
                            "InstallNest", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    catch { }
                    e.Handled = true;
                };
                var window = new MainWindow();
                application.Run(window);
                return 0;
            }
            catch (Exception ex)
            {
                LogError("Startup", ex);
                try
                {
                    MessageBox.Show(
                        L.T("InstallNest no pudo iniciar.\n\n", "InstallNest could not start.\n\n")
                        + ex.Message
                        + L.T("\n\nDetalle guardado en:\n", "\n\nDetails saved to:\n")
                        + ErrorLogPath,
                        "InstallNest", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch { }
                return 1;
            }
        }
    }
}
