using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace ValcoWord
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Valco.UI.OpaqueWindows.Install();   // stay readable under transparency mods (Windhawk etc.)
            DispatcherUnhandledException += (s, a) =>
            {
                a.Handled = true;
                var ex = a.Exception;
                // where it happened: the first frames in Valco Word's own code, shown and logged so it can be fixed
                string where = "";
                try
                {
                    var frames = (ex.StackTrace ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Contains("ValcoWord.") || l.Contains("Valco.UI.")).Take(3)
                        .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"^at |\(.*$| in .*$", "").Trim());
                    where = string.Join("\n", frames);
                    var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Valco", "Word");
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "errors.log"), $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {typeof(App).Assembly.GetName().Version}\n{ex}\n\n");
                }
                catch { }
                try { VistaDialog.Error(Current?.MainWindow, ex.Message + (where.Length > 0 ? "\n\nWhere: " + where : "") + "\n\nDetails are saved in %APPDATA%\\Valco\\Word\\errors.log.", "Something went wrong"); } catch { }
            };
            Settings.Load();
            // name and initials typed into Valco Office Setup (User Information tab)
            try
            {
                using var ui = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valco\Office\UserInfo");
                if (ui != null)
                {
                    if (string.IsNullOrWhiteSpace(Settings.Current.UserName) && ui.GetValue("UserName") is string un && un.Length > 0) Settings.Current.UserName = un;
                    if (string.IsNullOrWhiteSpace(Settings.Current.Initials) && ui.GetValue("Initials") is string ini && ini.Length > 0) Settings.Current.Initials = ini;
                }
            }
            catch { }
            StyleDef.Init();
            ShutdownMode = ShutdownMode.OnLastWindowClose;

            var files = e.Args.Where(File.Exists).ToList();
            var recovered = AutoRecover.Pending();
            MainWindow first;
            try { first = new MainWindow(); }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), "Valco Word couldn't start");
                Shutdown();
                return;
            }
            if (files.Count == 0)
            {
                var w = first;
                MainWindow = w;
                w.Show();
                if (recovered.Count > 0) w.OfferRecovery(recovered);
            }
            else
            {
                foreach (var f in files)
                {
                    var w = first ?? new MainWindow();
                    first = null;
                    MainWindow ??= w;
                    w.Show();
                    w.OpenFile(f);
                }
            }
        }
    }
}
