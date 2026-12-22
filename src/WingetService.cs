using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace InstallNest
{
    /// <summary>
    /// Catálogo e instalación con winget local, sin servidor propio:
    /// búsqueda con caché en disco (fluidez y uso sin conexión),
    /// cruce con lo instalado y lote con progreso, como AppNest.
    /// </summary>
    public static class WingetService
    {
        public static string WingetExecutable
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("INSTALLNEST_WINGET");
                return string.IsNullOrWhiteSpace(env) ? "winget.exe" : env;
            }
        }

        private static string CacheDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "InstallNest", "cache");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static bool IsValidId(string id)
        {
            return !string.IsNullOrWhiteSpace(id)
                && Regex.IsMatch(id.Trim(), @"^[A-Za-z0-9][A-Za-z0-9._+\-]*\.[A-Za-z0-9._+\-]+$");
        }

        // ---------- Búsqueda en el catálogo ----------

        public class SearchResult
        {
            public List<CatalogApp> Apps = new List<CatalogApp>();
            public bool FromCache;
            public string Error = "";
        }

        public static async Task<SearchResult> SearchAsync(string query, CancellationToken ct)
        {
            var result = new SearchResult();
            query = (query ?? "").Trim();
            if (query.Length == 0) return result;
            if (Program.Simulate)
            {
                result.Apps = FakeCatalog(query);
                return result;
            }

            string cacheFile = Path.Combine(CacheDir, "search-" + Hash(query.ToLowerInvariant()) + ".tsv");
            List<CatalogApp> cached = ReadCache(cacheFile, TimeSpan.FromHours(24));
            if (cached != null)
            {
                result.Apps = cached;
                result.FromCache = true;
                return result;
            }

            var lines = new List<string>();
            int code = await RunAsync(
                "search \"" + query.Replace("\"", "") + "\" --source winget --count 60"
                + " --accept-source-agreements --disable-interactivity",
                delegate(string line) { lock (lines) lines.Add(line); }, ct).ConfigureAwait(false);
            result.Apps = ParseTable(lines, false);
            if (result.Apps.Count > 0)
            {
                WriteCache(cacheFile, result.Apps);
                return result;
            }
            // Sin resultados o winget falló: caché antigua si existe (offline).
            List<CatalogApp> stale = ReadCache(cacheFile, TimeSpan.FromDays(3650));
            if (stale != null && stale.Count > 0)
            {
                result.Apps = stale;
                result.FromCache = true;
                return result;
            }
            if (code != 0)
                result.Error = L.T(
                    "winget no respondió. Comprueba que el Instalador de aplicaciones de Microsoft Store está actualizado y que hay internet.",
                    "winget did not respond. Check that Microsoft Store's App Installer is up to date and that you are online.");
            return result;
        }


        // ---------- Catálogo completo ----------

        /// <summary>
        /// Todo el catálogo winget (17.000+ paquetes) para Descubrir con
        /// scroll infinito y filtro en vivo. Fuente oficial sin servidor
        /// propio: el índice público de Microsoft (source.msix ->
        /// Public/index.db, SQLite leído con winsqlite3 de Windows),
        /// con caché TSV de 24 h. Si eso falla, `winget search --query ""`;
        /// si tampoco, la caché antigua. La primera vez descarga ~24 MB.
        /// </summary>
        public static async Task<SearchResult> CatalogAsync(bool forceRefresh, CancellationToken ct)
        {
            try { return await CatalogCoreAsync(forceRefresh, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // Nunca tumbar la ventana por el catálogo.
                Program.LogError("CatalogAsync", ex);
                var fail = new SearchResult();
                fail.Error = L.T(
                    "No se pudo cargar el catálogo. Esenciales y Mis aplicaciones siguen disponibles; pulsa «Actualizar catálogo» para reintentarlo.",
                    "The catalog could not be loaded. Essentials and My apps are still available; press \u201cRefresh catalog\u201d to retry.");
                return fail;
            }
        }

        private static async Task<SearchResult> CatalogCoreAsync(bool forceRefresh, CancellationToken ct)
        {
            var result = new SearchResult();
            if (Program.Simulate)
            {
                result.Apps = FakeFullCatalog();
                return result;
            }
            string cacheFile = Path.Combine(CacheDir, "catalog.tsv");
            if (!forceRefresh)
            {
                List<CatalogApp> cached = ReadCache(cacheFile, TimeSpan.FromHours(24));
                if (cached != null && cached.Count > 1000)
                {
                    result.Apps = cached;
                    result.FromCache = true;
                    return result;
                }
            }
            try
            {
                List<CatalogApp> apps = await Task.Factory.StartNew(
                    delegate { return DownloadCatalogIndex(ct); }, ct).ConfigureAwait(false);
                if (apps != null && apps.Count > 1000)
                {
                    SortCatalog(apps);
                    WriteCache(cacheFile, apps);
                    result.Apps = apps;
                    return result;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Program.LogError("CatalogIndex", ex); /* cae al plan B */ }

            // Plan B: winget search con consulta vacía = todo el catálogo.
            try
            {
                var lines = new List<string>();
                await RunAsync(
                    "search --query \"\" --source winget"
                    + " --accept-source-agreements --disable-interactivity",
                    delegate(string line) { lock (lines) lines.Add(line); }, ct).ConfigureAwait(false);
                List<CatalogApp> apps = ParseTable(lines, false);
                if (apps.Count > 0)
                {
                    SortCatalog(apps);
                    if (apps.Count > 1000) WriteCache(cacheFile, apps);
                    result.Apps = apps;
                    return result;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            List<CatalogApp> stale = ReadCache(cacheFile, TimeSpan.FromDays(3650));
            if (stale != null && stale.Count > 0)
            {
                result.Apps = stale;
                result.FromCache = true;
                return result;
            }
            result.Error = L.T(
                "No se pudo cargar el catálogo. Comprueba tu conexión y que el Instalador de aplicaciones de Microsoft Store está actualizado; luego pulsa «Actualizar catálogo».",
                "The catalog could not be loaded. Check your connection and that Microsoft Store's App Installer is up to date; then press \u201cRefresh catalog\u201d.");
            return result;
        }

        private static void SortCatalog(List<CatalogApp> apps)
        {
            apps.Sort(delegate(CatalogApp a, CatalogApp b)
            {
                int n = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                return n != 0 ? n : StringComparer.OrdinalIgnoreCase.Compare(a.Id, b.Id);
            });
        }

        /// <summary>Filtro en vivo de Descubrir: nombre, ID o editor.</summary>
        public static List<CatalogApp> FilterCatalog(List<CatalogApp> catalog, string query)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) return new List<CatalogApp>(catalog);
            string[] tokens = query.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var hits = new List<CatalogApp>();
            foreach (CatalogApp a in catalog)
            {
                bool ok = true;
                foreach (string token in tokens)
                {
                    if (a.Name.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0
                        && a.Id.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0
                        && a.Publisher.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0)
                    { ok = false; break; }
                }
                if (ok) hits.Add(a);
            }
            return hits;
        }

        private static List<CatalogApp> DownloadCatalogIndex(CancellationToken ct)
        {
            string msix = Path.Combine(CacheDir, "source.msix.tmp");
            string db = Path.Combine(CacheDir, "index.db.tmp");
            try
            {
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                using (var client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "InstallNest/0.1.0 (AkkuWorld)";
                    client.DownloadFile("https://cdn.winget.microsoft.com/cache/source.msix", msix);
                }
                ct.ThrowIfCancellationRequested();
                bool extracted = false;
                using (FileStream fs = File.OpenRead(msix))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        if (string.Equals(entry.FullName, "Public/index.db",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            using (Stream input = entry.Open())
                            using (FileStream output = File.Create(db))
                                input.CopyTo(output);
                            extracted = true;
                            break;
                        }
                    }
                }
                if (!extracted) return null;
                return ReadCatalogIndex(db);
            }
            finally
            {
                try { if (File.Exists(msix)) File.Delete(msix); } catch { }
                try { if (File.Exists(db)) File.Delete(db); } catch { }
            }
        }

        /// <summary>Lee Public/index.db (SQLite) con winsqlite3, de serie en Windows.</summary>
        private static List<CatalogApp> ReadCatalogIndex(string dbPath)
        {
            IntPtr handle = IntPtr.Zero;
            IntPtr stmt = IntPtr.Zero;
            try
            {
                byte[] pathBytes = Encoding.UTF8.GetBytes(dbPath + "\0");
                if (SqliteOpen(pathBytes, out handle, 1 /*SQLITE_OPEN_READONLY*/, IntPtr.Zero) != 0)
                    return null;
                const string sql =
                    "SELECT ids.id, names.name, versions.version FROM manifest "
                    + "JOIN ids ON ids.rowid = manifest.id "
                    + "JOIN names ON names.rowid = manifest.name "
                    + "JOIN versions ON versions.rowid = manifest.version";
                byte[] sqlBytes = Encoding.UTF8.GetBytes(sql + "\0");
                if (SqlitePrepare(handle, sqlBytes, -1, out stmt, IntPtr.Zero) != 0)
                    return null;
                var byId = new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
                int rc;
                while ((rc = SqliteStep(stmt)) == 100 /*SQLITE_ROW*/)
                {
                    string id = SqliteColumnText(stmt, 0);
                    string name = SqliteColumnText(stmt, 1);
                    string version = SqliteColumnText(stmt, 2);
                    if (!IsValidId(id) || string.IsNullOrWhiteSpace(name)) continue;
                    CatalogApp existing;
                    if (!byId.TryGetValue(id, out existing))
                    {
                        byId[id] = new CatalogApp
                        {
                            Name = name.Trim(), Id = id,
                            Version = (version ?? "").Trim(), Source = "winget"
                        };
                    }
                    else if (CompareVersions(version, existing.Version) > 0)
                    {
                        existing.Version = (version ?? "").Trim();
                        existing.Name = name.Trim();
                    }
                }
                if (rc != 101 /*SQLITE_DONE*/)
                    Program.LogError("ReadCatalogIndex",
                        new InvalidOperationException("sqlite3_step devolvió " + rc));
                return new List<CatalogApp>(byId.Values);
            }
            finally
            {
                if (stmt != IntPtr.Zero) try { SqliteFinalize(stmt); } catch { }
                if (handle != IntPtr.Zero) try { SqliteClose(handle); } catch { }
            }
        }

        /// <summary>Compara versiones tipo winget: segmentos numéricos y sufijos.</summary>
        public static int CompareVersions(string a, string b)
        {
            a = (a ?? "").Trim(); b = (b ?? "").Trim();
            if (a.Length == 0) return b.Length == 0 ? 0 : -1;
            if (b.Length == 0) return 1;
            string[] pa = Regex.Split(a, "[.\\-_+]");
            string[] pb = Regex.Split(b, "[.\\-_+]");
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                string sa = i < pa.Length ? pa[i] : "0";
                string sb = i < pb.Length ? pb[i] : "0";
                long na, nb;
                bool ia = long.TryParse(sa, out na);
                bool ib = long.TryParse(sb, out nb);
                if (ia && ib)
                {
                    if (na != nb) return na < nb ? -1 : 1;
                }
                else
                {
                    int c = StringComparer.OrdinalIgnoreCase.Compare(sa, sb);
                    if (c != 0) return c;
                }
            }
            return 0;
        }

        private static string SqliteColumnText(IntPtr stmt, int column)
        {
            IntPtr ptr = SqliteColumnTextPtr(stmt, column);
            if (ptr == IntPtr.Zero) return "";
            // Longitud exacta de SQLite, sin escanear memoria buscando el NUL.
            int length = SqliteColumnBytes(stmt, column);
            if (length <= 0) return "";
            byte[] bytes = new byte[length];
            Marshal.Copy(ptr, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }

        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open_v2", CallingConvention = CallingConvention.Cdecl)]
        private static extern int SqliteOpen(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_prepare_v2", CallingConvention = CallingConvention.Cdecl)]
        private static extern int SqlitePrepare(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);
        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_step", CallingConvention = CallingConvention.Cdecl)]
        private static extern int SqliteStep(IntPtr stmt);
        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_text", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr SqliteColumnTextPtr(IntPtr stmt, int column);
        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_bytes", CallingConvention = CallingConvention.Cdecl)]
        private static extern int SqliteColumnBytes(IntPtr stmt, int column);
        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_finalize", CallingConvention = CallingConvention.Cdecl)]
        private static extern int SqliteFinalize(IntPtr stmt);
        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close", CallingConvention = CallingConvention.Cdecl)]
        private static extern int SqliteClose(IntPtr db);

        // ---------- Instaladas y actualizaciones ----------

        /// <summary>Mapa ID -> app instalada (versión instalada y disponible).</summary>
        public static async Task<Dictionary<string, CatalogApp>> InstalledAsync(CancellationToken ct)
        {
            try { return await InstalledCoreAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Program.LogError("InstalledAsync", ex);
                return new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static async Task<Dictionary<string, CatalogApp>> InstalledCoreAsync(CancellationToken ct)
        {
            var map = new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
            if (Program.Simulate)
            {
                foreach (CatalogApp a in FakeInstalled()) map[a.Id] = a;
                return map;
            }
            var lines = new List<string>();
            await RunAsync(
                "list --source winget --accept-source-agreements --disable-interactivity",
                delegate(string line) { lock (lines) lines.Add(line); }, ct).ConfigureAwait(false);
            foreach (CatalogApp a in ParseTable(lines, true)) map[a.Id] = a;
            return map;
        }

        /// <summary>Cruza una lista del catálogo con lo instalado.</summary>
        public static void ApplyInstalled(IEnumerable<CatalogApp> apps, Dictionary<string, CatalogApp> installed)
        {
            if (installed == null) return;
            foreach (CatalogApp a in apps)
            {
                CatalogApp found;
                if (installed.TryGetValue(a.Id, out found))
                {
                    a.InstalledVersion = found.InstalledVersion;
                    a.AvailableVersion = found.AvailableVersion;
                }
                else
                {
                    a.InstalledVersion = "";
                    a.AvailableVersion = "";
                }
                a.Refresh();
            }
        }

        // ---------- Lote: instalar / actualizar / desinstalar ----------

        public static async Task<BatchSummary> RunBatchAsync(
            IList<CatalogApp> apps, AppAction action, bool simulate,
            Action<int, int, CatalogApp, string> onProgress, CancellationToken ct)
        {
            var summary = new BatchSummary();
            int total = apps.Count;
            var log = new StringBuilder();
            log.AppendLine("InstallNest " + action + " "
                + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                + (simulate ? " (simulación/simulation)" : ""));

            for (int i = 0; i < total; i++)
            {
                ct.ThrowIfCancellationRequested();
                CatalogApp app = apps[i];
                int n = i + 1;
                if (simulate || Program.Simulate)
                {
                    app.Status = RowStatus.Simulated;
                    app.Detail = L.T("Se haría con winget", "Would run with winget");
                    summary.Simulated++;
                    log.AppendLine("[" + n + "/" + total + "] SIMULADO " + app.Id);
                    if (onProgress != null) onProgress(n, total, app, null);
                    await Task.Delay(70, ct).ConfigureAwait(false);
                    continue;
                }

                if (action == AppAction.Install && app.IsInstalled)
                {
                    app.Status = RowStatus.Already;
                    summary.Already++;
                    if (onProgress != null) onProgress(n, total, app, null);
                    continue;
                }

                app.Status = RowStatus.Working;
                if (onProgress != null) onProgress(n, total, app, null);

                string verb = action == AppAction.Install ? "install"
                            : action == AppAction.Upgrade ? "upgrade" : "uninstall";
                string args = verb + " --id " + app.Id + " --exact --source winget --silent"
                    + " --accept-package-agreements --accept-source-agreements --disable-interactivity";
                int code = await RunAsync(args,
                    delegate(string line) { if (onProgress != null) onProgress(n, total, app, line); },
                    ct).ConfigureAwait(false);

                if (code != 0 && action == AppAction.Install)
                {
                    if (onProgress != null) onProgress(n, total, app,
                        L.T("Reintentando sin modo silencioso…", "Retrying without silent mode…"));
                    code = await RunAsync(
                        "install --id " + app.Id + " --exact --source winget"
                        + " --accept-package-agreements --accept-source-agreements --disable-interactivity",
                        delegate(string line) { if (onProgress != null) onProgress(n, total, app, line); },
                        ct).ConfigureAwait(false);
                }

                bool ok = code == 0;
                if (!ok && action != AppAction.Uninstall)
                    ok = await IsInstalledAsync(app.Id, ct).ConfigureAwait(false);
                if (!ok && action == AppAction.Uninstall)
                    ok = !await IsInstalledAsync(app.Id, ct).ConfigureAwait(false);

                if (ok)
                {
                    app.Status = RowStatus.Done;
                    app.Detail = action == AppAction.Install ? L.T("Instalada ✓", "Installed ✓")
                               : action == AppAction.Upgrade ? L.T("Actualizada ✓", "Updated ✓")
                               : L.T("Desinstalada ✓", "Uninstalled ✓");
                    if (action == AppAction.Uninstall) { app.InstalledVersion = ""; app.AvailableVersion = ""; }
                    else if (action == AppAction.Upgrade && app.AvailableVersion.Length > 0)
                    { app.InstalledVersion = app.AvailableVersion; app.AvailableVersion = ""; }
                    else if (action == AppAction.Install && app.Version.Length > 0)
                        app.InstalledVersion = app.Version;
                    summary.Done++;
                    log.AppendLine("[" + n + "/" + total + "] OK " + app.Id);
                }
                else
                {
                    app.Status = RowStatus.Failed;
                    app.Detail = L.T("No se pudo confirmar (código ", "Could not confirm (code ") + code + ")";
                    summary.Failed++;
                    summary.Review.Add(app.Name + " (" + app.Id + ")");
                    log.AppendLine("[" + n + "/" + total + "] REVISAR " + app.Id + " código " + code);
                }
                app.Refresh();
                if (onProgress != null) onProgress(n, total, app, null);
            }

            log.AppendLine("Resumen/Summary: ok=" + summary.Done + " ya=" + summary.Already
                + " revisar=" + summary.Failed + " simuladas=" + summary.Simulated);
            try
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "InstallNest.log"),
                    log.ToString(), new UTF8Encoding(true));
            }
            catch { }
            return summary;
        }

        private static async Task<bool> IsInstalledAsync(string id, CancellationToken ct)
        {
            var output = new StringBuilder();
            int code = await RunAsync(
                "list --exact --id " + id + " --source winget --accept-source-agreements --disable-interactivity",
                delegate(string line) { lock (output) output.AppendLine(line); }, ct).ConfigureAwait(false);
            return code == 0 && output.ToString().IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---------- Proceso winget ----------

        public static Task<int> RunAsync(string arguments, Action<string> onLine, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<int>();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = WingetExecutable,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                DataReceivedEventHandler handler = delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    string clean = Regex.Replace(e.Data, "\\u001b\\[[0-?]*[ -/]*[@-~]", "");
                    if (onLine != null) onLine(clean);
                };
                process.OutputDataReceived += handler;
                process.ErrorDataReceived += handler;
                process.Exited += delegate
                {
                    try { tcs.TrySetResult(process.ExitCode); }
                    catch { tcs.TrySetResult(-1); }
                };
                if (!process.Start()) { tcs.TrySetResult(-1); return tcs.Task; }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                ct.Register(delegate { try { if (!process.HasExited) process.Kill(); } catch { } });
            }
            catch { tcs.TrySetResult(-1); }
            return tcs.Task;
        }

        // ---------- Parseo de tablas winget ----------

        /// <summary>
        /// Filas "Nombre  Id.Editor  Versión  [Disponible]  Origen".
        /// El ID contiene punto; el nombre puede venir truncado con ….
        /// </summary>
        public static List<CatalogApp> ParseTable(List<string> lines, bool installedList)
        {
            var apps = new List<CatalogApp>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rx = new Regex(@"^(.+?)\s{2,}(\S+\.\S+)\s{2,}(\S+)(?:\s{2,}(\S+))?(?:\s{2,}(\S+))?\s*$");
            foreach (string raw in lines)
            {
                string line = (raw ?? "").TrimEnd();
                if (line.Trim().Length == 0) continue;
                if (Regex.IsMatch(line, @"^[\-\s]+$")) continue;
                Match m = rx.Match(line);
                if (!m.Success) continue;
                string id = m.Groups[2].Value.Trim();
                if (!IsValidId(id)) continue;
                if (string.Equals(id, "Id", StringComparison.OrdinalIgnoreCase)) continue;
                string name = m.Groups[1].Value.Trim();
                if (name == "Name" || name == "Nombre") continue;
                if (!seen.Add(id)) continue;
                var app = new CatalogApp { Name = name, Id = id };
                if (installedList)
                {
                    app.InstalledVersion = m.Groups[3].Value.Trim();
                    // list: Versión Disponible Origen — si hay 5 grupos, el 4º es disponible
                    if (m.Groups[5].Success && m.Groups[4].Success)
                    {
                        app.AvailableVersion = m.Groups[4].Value.Trim();
                        app.Source = m.Groups[5].Value.Trim();
                    }
                    else if (m.Groups[4].Success) app.Source = m.Groups[4].Value.Trim();
                }
                else
                {
                    app.Version = m.Groups[3].Value.Trim();
                    if (m.Groups[4].Success) app.Source = m.Groups[4].Value.Trim();
                }
                apps.Add(app);
            }
            return apps;
        }

        // ---------- Caché de búsqueda ----------

        private static string Hash(string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static List<CatalogApp> ReadCache(string file, TimeSpan maxAge)
        {
            try
            {
                if (!File.Exists(file)) return null;
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > maxAge) return null;
                var apps = new List<CatalogApp>();
                foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 3 || !IsValidId(f[1])) continue;
                    apps.Add(new CatalogApp
                    {
                        Name = f[0], Id = f[1], Version = f[2],
                        Source = f.Length > 3 ? f[3] : "winget"
                    });
                }
                return apps.Count > 0 ? apps : null;
            }
            catch { return null; }
        }

        private static void WriteCache(string file, List<CatalogApp> apps)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (CatalogApp a in apps)
                    sb.Append(a.Name.Replace("\t", " ")).Append('\t').Append(a.Id).Append('\t')
                      .Append(a.Version).Append('\t').Append(a.Source).Append('\n');
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        // ---------- Datos de simulación ----------

        private static List<CatalogApp> FakeCatalog(string query)
        {
            var all = Essentials.All();
            foreach (CatalogApp a in all) a.Version = "1.0.0";
            var hits = new List<CatalogApp>();
            foreach (CatalogApp a in all)
                if (a.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || a.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    hits.Add(a);
            return hits.Count > 0 ? hits : all;
        }


        private static List<CatalogApp> FakeFullCatalog()
        {
            var all = Essentials.All();
            foreach (CatalogApp a in all) a.Version = "1.0.0";
            string[] words = { "Editor", "Player", "Studio", "Tools", "Browser", "Chat",
                               "Notes", "Cloud", "Photo", "Music", "Code", "Sync" };
            for (int i = 1; i <= 600; i++)
            {
                string word = words[i % words.Length];
                all.Add(new CatalogApp
                {
                    Name = word + " de ejemplo " + i,
                    Id = "Ejemplo" + (i % 40) + "." + word + i,
                    Version = "1." + (i % 9) + ".0",
                    Source = "winget"
                });
            }
            SortCatalog(all);
            return all;
        }

        private static List<CatalogApp> FakeInstalled()
        {
            return new List<CatalogApp>
            {
                new CatalogApp { Name = "Google Chrome", Id = "Google.Chrome", InstalledVersion = "131.0", AvailableVersion = "132.0" },
                new CatalogApp { Name = "VLC", Id = "VideoLAN.VLC", InstalledVersion = "3.0.21" },
                new CatalogApp { Name = "7-Zip", Id = "7zip.7zip", InstalledVersion = "24.09" },
                new CatalogApp { Name = "Spotify", Id = "Spotify.Spotify", InstalledVersion = "1.2.0" },
            };
        }
    }
}
