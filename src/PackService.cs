using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace InstallNest
{
    /// <summary>
    /// Packs locales sin cuenta, en el mismo formato .appnest de AppNest
    /// (zip con apps-winget.json + lista-seleccionada.csv + LEEME.txt):
    /// un pack de InstallNest se restaura en AppNest y una copia de
    /// AppNest se abre aquí como pack.
    /// </summary>
    public static class PackService
    {
        public const string ManifestFileName = "apps-winget.json";
        public const string CsvFileName = "lista-seleccionada.csv";
        public const string ReadmeFileName = "LEEME.txt";
        public const string ManualFileName = "apps-manuales.txt";

        private static readonly UTF8Encoding Utf8Bom = new UTF8Encoding(true);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static void SavePack(string filePath, IList<CatalogApp> apps, string packName)
        {
            if (apps == null || apps.Count == 0)
                throw new InvalidOperationException(L.T(
                    "No hay ninguna aplicación seleccionada para el pack.",
                    "No apps are selected for the pack."));
            var sorted = new List<CatalogApp>(apps);
            sorted.Sort(delegate(CatalogApp a, CatalogApp b)
            { return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name); });

            using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                AddText(zip, ManifestFileName, BuildManifest(sorted), Utf8NoBom);
                AddText(zip, CsvFileName, BuildCsv(sorted), Utf8Bom);
                AddText(zip, ManualFileName, BuildManual(sorted), Utf8Bom);
                AddText(zip, ReadmeFileName, BuildReadme(sorted, packName), Utf8Bom);
            }
        }

        public static List<CatalogApp> LoadPack(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException(L.T("Ese archivo ya no existe.", "That file no longer exists."));
            string manifest, csv;
            try
            {
                using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    manifest = ReadEntry(zip, ManifestFileName);
                    csv = ReadEntry(zip, CsvFileName);
                }
            }
            catch (InvalidDataException)
            {
                throw new InvalidDataException(L.T(
                    "Ese archivo no es un pack válido. Elige un .appnest de InstallNest o una copia de AppNest.",
                    "That file is not a valid pack. Choose an InstallNest .appnest pack or an AppNest backup."));
            }
            if (manifest == null)
                throw new InvalidDataException(L.T(
                    "Ese archivo no es un pack: falta " + ManifestFileName + " dentro.",
                    "That file is not a pack: " + ManifestFileName + " is missing inside."));

            var byId = new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(csv))
            {
                foreach (string[] f in ParseCsv(csv))
                {
                    if (f.Length < 5 || f[0] == "Nombre" || f[0] == "Name") continue;
                    string id = f[4].Trim();
                    if (!WingetService.IsValidId(id)) continue;
                    byId[id] = new CatalogApp
                    {
                        Name = f[0], Version = f[1], Id = id, IsSelected = true
                    };
                }
            }
            var apps = new List<CatalogApp>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(manifest, "\"PackageIdentifier\"\\s*:\\s*\"([^\"]+)\""))
            {
                string id = m.Groups[1].Value.Trim();
                if (!WingetService.IsValidId(id) || !seen.Add(id)) continue;
                CatalogApp app;
                if (!byId.TryGetValue(id, out app))
                    app = new CatalogApp { Name = id, Id = id, IsSelected = true };
                apps.Add(app);
            }
            apps.Sort(delegate(CatalogApp a, CatalogApp b)
            { return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name); });
            return apps;
        }

        private static void AddText(ZipArchive zip, string name, string text, Encoding enc)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (Stream s = entry.Open())
            {
                byte[] bytes = enc.GetBytes(text);
                s.Write(bytes, 0, bytes.Length);
            }
        }

        private static string ReadEntry(ZipArchive zip, string name)
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string entryName = entry.FullName.Replace('\\', '/');
                int slash = entryName.LastIndexOf('/');
                if (slash >= 0) entryName = entryName.Substring(slash + 1);
                if (!string.Equals(entryName, name, StringComparison.OrdinalIgnoreCase)) continue;
                using (Stream s = entry.Open())
                using (var reader = new StreamReader(s, Encoding.UTF8, true))
                    return reader.ReadToEnd();
            }
            return null;
        }

        public static string JsonEscape(string value)
        {
            if (value == null) return "";
            var sb = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static string BuildManifest(List<CatalogApp> apps)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"$schema\": \"https://aka.ms/winget-packages.schema.2.0.json\",");
            sb.AppendLine("  \"CreationDate\": \"" + DateTimeOffset.Now.ToString(
                "yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture) + "\",");
            sb.AppendLine("  \"Sources\": [");
            sb.AppendLine("    {");
            sb.AppendLine("      \"Packages\": [");
            for (int i = 0; i < apps.Count; i++)
            {
                sb.AppendLine("        {");
                sb.AppendLine("          \"PackageIdentifier\": \"" + JsonEscape(apps[i].Id) + "\"");
                sb.Append("        }");
                if (i < apps.Count - 1) sb.Append(",");
                sb.AppendLine();
            }
            sb.AppendLine("      ],");
            sb.AppendLine("      \"SourceDetails\": {");
            sb.AppendLine("        \"Argument\": \"https://cdn.winget.microsoft.com/cache\",");
            sb.AppendLine("        \"Identifier\": \"Microsoft.Winget.Source_8wekyb3d8bbwe\",");
            sb.AppendLine("        \"Name\": \"winget\",");
            sb.AppendLine("        \"Type\": \"Microsoft.PreIndexed.Package\"");
            sb.AppendLine("      }");
            sb.AppendLine("    }");
            sb.AppendLine("  ],");
            sb.AppendLine("  \"WinGetVersion\": \"1.0.0\"");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string CsvField(string value)
        {
            if (value == null) value = "";
            bool quote = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
                || value.StartsWith(" ") || value.EndsWith(" ");
            if (!quote) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string BuildCsv(List<CatalogApp> apps)
        {
            var sb = new StringBuilder();
            sb.Append(L.T("Nombre,Version,Editorial,Instalacion,IdWinget,Arquitectura\r\n",
                          "Name,Version,Publisher,Install,WingetId,Architecture\r\n"));
            foreach (CatalogApp a in apps)
            {
                string[] f = { a.Name ?? "", a.Version ?? "", a.Publisher,
                               L.T("Automática", "Automatic"), a.Id ?? "", "" };
                for (int i = 0; i < f.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(CsvField(f[i]));
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        private static string BuildManual(List<CatalogApp> apps)
        {
            var sb = new StringBuilder();
            sb.AppendLine(L.T("PACK DE APLICACIONES - INSTALACION MANUAL",
                              "APP PACK - MANUAL INSTALL"));
            sb.AppendLine();
            sb.AppendLine(L.T(
                "Todas las aplicaciones de este pack se instalan automaticamente con winget; no hay ninguna manual.",
                "Every app in this pack installs automatically with winget; there are no manual ones."));
            return sb.ToString();
        }

        private static string BuildReadme(List<CatalogApp> apps, string packName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("============================================================");
            sb.AppendLine(" PACK DE APLICACIONES - InstallNest (AkkuWorld)");
            sb.AppendLine("============================================================");
            if (!string.IsNullOrWhiteSpace(packName))
                sb.AppendLine(L.T("Pack: ", "Pack: ") + packName);
            sb.AppendLine(L.T("Creado: ", "Created: ")
                + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine(L.T("Aplicaciones: ", "Apps: ") + apps.Count);
            sb.AppendLine();
            sb.AppendLine(L.T(
                "Este archivo guarda la LISTA de aplicaciones elegidas, no sus instaladores.",
                "This file holds the LIST of chosen apps, not their installers."));
            sb.AppendLine(L.T(
                "Ábrelo con InstallNest (pestaña Packs) o restaúralo con AppNest: el formato es el mismo .appnest.",
                "Open it with InstallNest (Packs tab) or restore it with AppNest: the .appnest format is the same."));
            sb.AppendLine(L.T(
                "En el equipo nuevo, winget descarga las versiones actuales desde internet.",
                "On the new computer, winget downloads the current versions from the internet."));
            sb.AppendLine();
            foreach (CatalogApp a in apps)
                sb.AppendLine("  - " + a.Name + " (" + a.Id + ")");
            return sb.ToString();
        }

        public static IEnumerable<string[]> ParseCsv(string text)
        {
            var rows = new List<string[]>();
            var field = new StringBuilder();
            var row = new List<string>();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else quoted = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { row.Add(field.ToString()); field.Length = 0; }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString()); field.Length = 0;
                    rows.Add(row.ToArray()); row = new List<string>();
                }
                else field.Append(c);
            }
            if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row.ToArray()); }
            return rows;
        }
    }
}
