using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace InstallNest
{
    public enum AppAction { Install, Upgrade, Uninstall }
    public enum RowStatus { Pending, Working, Done, Already, Failed, Simulated }

    /// <summary>Aplicación del catálogo winget o instalada en el equipo.</summary>
    public class CatalogApp : INotifyPropertyChanged
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public string Version { get; set; }          // versión del catálogo (o disponible)
        public string Source { get; set; }
        public string CategoryEs { get; set; }
        public string CategoryEn { get; set; }
        public string InstalledVersion { get; set; } // "" = no instalada
        public string AvailableVersion { get; set; } // actualización disponible, si la hay
        public RowStatus Status { get; set; }
        public string Detail { get; set; }

        private bool _isSelected;
        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChangedEventHandler h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs("IsSelected"));
            }
        }

        public CatalogApp()
        {
            Name = ""; Id = ""; Version = ""; Source = "winget";
            CategoryEs = ""; CategoryEn = "";
            InstalledVersion = ""; AvailableVersion = "";
            Status = RowStatus.Pending; Detail = "";
        }

        /// <summary>Línea secundaria de la fila: editor · ID · versión · fuente.</summary>
        public string MetaText
        {
            get
            {
                return Publisher + " · " + Id
                    + (VersionText.Length > 0 ? " · " + VersionText : "")
                    + " · " + Source;
            }
        }

        // Colores de la insignia de estado (lista virtualizada de Descubrir).
        public System.Windows.Media.Brush BadgeBackground
        {
            get
            {
                if (HasUpdate) return Palette.AmberSoftBg;
                if (IsInstalled || Status == RowStatus.Done || Status == RowStatus.Already)
                    return Palette.VioletSoftBg;
                if (Status == RowStatus.Failed) return Palette.Solid("#2E1420");
                return Palette.SurfaceAlt;
            }
        }
        public System.Windows.Media.Brush BadgeBorder
        {
            get
            {
                if (HasUpdate) return Palette.AmberSoftBorder;
                if (IsInstalled || Status == RowStatus.Done || Status == RowStatus.Already)
                    return Palette.VioletSoftBorder;
                if (Status == RowStatus.Failed) return Palette.Solid("#5B2138");
                return Palette.Border;
            }
        }
        public System.Windows.Media.Brush BadgeForeground
        {
            get
            {
                if (HasUpdate) return Palette.Amber;
                if (IsInstalled || Status == RowStatus.Done || Status == RowStatus.Already)
                    return Palette.VioletBright;
                if (Status == RowStatus.Failed) return Palette.Rose;
                return Palette.TextSecondary;
            }
        }
        public System.Windows.Media.Brush RowBorder
        {
            get { return IsSelected ? Palette.VioletSoftBorder : Palette.Border; }
        }

        public bool IsInstalled { get { return InstalledVersion.Length > 0; } }
        public bool HasUpdate
        {
            get
            {
                return IsInstalled && AvailableVersion.Length > 0
                    && !string.Equals(AvailableVersion, InstalledVersion, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>Editor según el ID exacto de winget (parte antes del primer punto).</summary>
        public string Publisher
        {
            get
            {
                int dot = Id.IndexOf('.');
                return dot > 0 ? Id.Substring(0, dot) : Id;
            }
        }

        public string Category { get { return L.T(CategoryEs, CategoryEn); } }

        public string StateText
        {
            get
            {
                if (Status == RowStatus.Working) return L.T("Trabajando…", "Working…");
                if (Status == RowStatus.Done) return Detail.Length > 0 ? Detail : L.T("Hecho ✓", "Done ✓");
                if (Status == RowStatus.Already) return L.T("Ya estaba ✓", "Already there ✓");
                if (Status == RowStatus.Failed) return L.T("Revisar", "Needs review");
                if (Status == RowStatus.Simulated) return L.T("Simulado", "Simulated");
                if (HasUpdate) return L.T("Actualización: ", "Update: ") + AvailableVersion;
                if (IsInstalled) return L.T("Ya instalada ✓", "Already installed ✓");
                return L.T("No instalada", "Not installed");
            }
        }

        public string VersionText
        {
            get
            {
                if (IsInstalled)
                    return L.T("Instalada: ", "Installed: ") + InstalledVersion
                        + (Version.Length > 0 && !HasUpdate ? "" : "");
                return Version.Length > 0 ? L.T("Versión ", "Version ") + Version : "";
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh()
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(""));
        }
    }

    public class BatchSummary
    {
        public int Done;
        public int Already;
        public int Failed;
        public int Simulated;
        public List<string> Review = new List<string>();
    }

    /// <summary>Esenciales curados para equipo nuevo (IDs exactos de winget).</summary>
    public static class Essentials
    {
        private static CatalogApp A(string name, string id, string catEs, string catEn)
        {
            return new CatalogApp { Name = name, Id = id, CategoryEs = catEs, CategoryEn = catEn };
        }

        public static List<CatalogApp> All()
        {
            return new List<CatalogApp>
            {
                A("Google Chrome", "Google.Chrome", "Navegadores", "Browsers"),
                A("Mozilla Firefox", "Mozilla.Firefox", "Navegadores", "Browsers"),
                A("Brave", "Brave.Brave", "Navegadores", "Browsers"),
                A("VLC", "VideoLAN.VLC", "Multimedia", "Media"),
                A("Spotify", "Spotify.Spotify", "Multimedia", "Media"),
                A("OBS Studio", "OBSProject.OBSStudio", "Multimedia", "Media"),
                A("Audacity", "Audacity.Audacity", "Multimedia", "Media"),
                A("HandBrake", "HandBrake.HandBrake", "Multimedia", "Media"),
                A("7-Zip", "7zip.7zip", "Utilidades", "Utilities"),
                A("Everything", "voidtools.Everything", "Utilidades", "Utilities"),
                A("Microsoft PowerToys", "Microsoft.PowerToys", "Utilidades", "Utilities"),
                A("ShareX", "ShareX.ShareX", "Utilidades", "Utilities"),
                A("Bitwarden", "Bitwarden.Bitwarden", "Utilidades", "Utilities"),
                A("Notepad++", "Notepad++.Notepad++", "Trabajo y estudio", "Work & study"),
                A("Visual Studio Code", "Microsoft.VisualStudioCode", "Trabajo y estudio", "Work & study"),
                A("Git", "Git.Git", "Trabajo y estudio", "Work & study"),
                A("Python 3.12", "Python.Python.3.12", "Trabajo y estudio", "Work & study"),
                A("LibreOffice", "TheDocumentFoundation.LibreOffice", "Trabajo y estudio", "Work & study"),
                A("Adobe Acrobat Reader", "Adobe.Acrobat.Reader.64-bit", "Trabajo y estudio", "Work & study"),
                A("Zoom", "Zoom.Zoom", "Comunicación", "Communication"),
                A("Discord", "Discord.Discord", "Comunicación", "Communication"),
                A("Telegram Desktop", "Telegram.TelegramDesktop", "Comunicación", "Communication"),
                A("GIMP", "GIMP.GIMP", "Creatividad", "Creativity"),
                A("Blender", "BlenderFoundation.Blender", "Creatividad", "Creativity"),
                A("Steam", "Valve.Steam", "Juegos", "Games"),
                A("Epic Games Launcher", "EpicGames.EpicGamesLauncher", "Juegos", "Games"),
                A("qBittorrent", "qBittorrent.qBittorrent", "Utilidades", "Utilities"),
                A("Windows Terminal", "Microsoft.WindowsTerminal", "Utilidades", "Utilities"),
            };
        }
    }
}
