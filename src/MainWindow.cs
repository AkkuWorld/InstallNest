using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace InstallNest
{
    /// <summary>
    /// InstallNest: descubridor/instalador winget de AkkuWorld.
    /// Hermana de AppNest (azul marino) y DriverNest (esmeralda), en violeta.
    /// Cambiar ES/EN reescribe textos en ESTA ventana sin perder estado.
    /// </summary>
    public class MainWindow : Window
    {
        private const string DonationUrl = "https://paypal.me/akkuworld";

        private readonly List<Action> _loc = new List<Action>();
        private readonly Dictionary<string, CatalogApp> _selected =
            new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, CatalogApp> _installedMap =
            new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
        private List<CatalogApp> _catalog = new List<CatalogApp>();
        private readonly Dictionary<string, CatalogApp> _catalogById =
            new Dictionary<string, CatalogApp>(StringComparer.OrdinalIgnoreCase);
        private int _filteredCount;
        private bool _catalogLoading;
        private bool _catalogFromCache;
        private string _catalogError = "";
        private bool _syncingSelection;
        private DispatcherTimer _filterTimer;
        private readonly List<CatalogApp> _essentials = Essentials.All();
        private List<CatalogApp> _packApps = new List<CatalogApp>();
        private string _packName = "";

        private int _page;
        private bool _busy;
        private bool _updating;
        private CancellationTokenSource _cts;
        private Func<string> _statusFn;

        private readonly NavItem[] _nav = new NavItem[4];
        private readonly Grid[] _pages = new Grid[5];
        private TextBlock _pageTitle;
        private TextBlock _pageSubtitle;
        private LanguageToggle _langToggle;
        private TextBlock _statusText;
        private Border _statusDot;
        private ProgressBar _progress;

        private TextBlock _selectedCount;
        private ModernButton _clearSelectionButton;
        private ModernButton _installSelectedButton;
        private ModernButton _simulateButton;
        private Button _updateButton;
        private TextBlock _updateIcon;
        private RotateTransform _updateSpin;
        private DispatcherTimer _updateTimer;

        private TextBox _searchBox;
        private TextBlock _searchHint;
        private ListBox _resultsList;
        private TextBlock _resultsEmpty;
        private TextBlock _resultsSummary;
        private Func<string> _resultsSummaryFn;
        private StackPanel _essentialsHost;
        private TextBox _installedSearchBox;
        private TextBlock _installedSearchHint;
        private StackPanel _installedHost;
        private TextBlock _installedSummary;
        private Func<string> _installedSummaryFn;
        private StackPanel _packHost;
        private TextBlock _packSummary;
        private Func<string> _packSummaryFn;
        private StackPanel _progressHost;
        private TextBlock _progressTitle;
        private TextBox _logBox;
        private ModernButton _cancelButton;
        private ModernButton _backButton;

        public MainWindow()
        {
            Title = "InstallNest — AkkuWorld";
            Width = 1180;
            Height = 790;
            MinWidth = 980;
            MinHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Palette.WindowBackground;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            FontFamily = Ui.FontBody;
            Foreground = Palette.TextPrimary;
            Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), Ui.ScrollBarStyle);
            try { Icon = LoadImage("InstallNest.Resources.logo.png"); } catch { }
            BuildUi();
            UpdateSelectionBar();
            foreach (CatalogApp a in _essentials) AttachSelectionSync(a);
            ShowPage(0);
            Loaded += delegate
            {
                // Cada carga aislada: si una falla, la ventana abre igual.
                try { LoadInstalledAsync(); }
                catch (Exception ex) { Program.LogError("LoadInstalled", ex); }
                try { LoadCatalogAsync(false); }
                catch (Exception ex)
                {
                    Program.LogError("LoadCatalog", ex);
                    _catalogError = L.T(
                        "No se pudo cargar el catálogo. Esenciales y Mis aplicaciones siguen disponibles; pulsa «Actualizar catálogo» para reintentarlo.",
                        "The catalog could not be loaded. Essentials and My apps are still available; press \u201cRefresh catalog\u201d to retry.");
                    RefreshSummaries();
                }
            };
        }

        private static BitmapImage LoadImage(string resource)
        {
            System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resource))
            {
                if (s == null) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = s;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { }
        }

        // ---------- Localización en caliente ----------

        private TextBlock T(string es, string en, double size, Brush fg, bool bold)
        {
            TextBlock tb = Ui.Text(L.T(es, en), size, fg, bold);
            _loc.Add(delegate { tb.Text = L.T(es, en); });
            return tb;
        }

        private void LocBtn(ModernButton button, string es, string en)
        {
            button.SetButtonText(L.T(es, en));
            _loc.Add(delegate { button.SetButtonText(L.T(es, en)); });
        }

        private void ApplyLanguage()
        {
            foreach (Action action in _loc) action();
            if (_statusFn != null) _statusText.Text = _statusFn();
            RefreshSummaries();
            RefreshAllRows();
            UpdateSelectionBar();
            ShowPage(_page);
            _langToggle.Refresh();
        }

        private void OnLanguageChanged(bool english)
        {
            if (english == L.English) return;
            L.SetEnglish(english);
            ApplyLanguage();
        }

        private void SetStatus(Func<string> fn)
        {
            _statusFn = fn;
            if (_statusText != null) _statusText.Text = fn();
        }

        // ---------- Estructura ----------

        private void BuildUi()
        {
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(268) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Content = root;

            UIElement sidebar = BuildSidebar();
            Grid.SetColumn(sidebar, 0);
            root.Children.Add(sidebar);

            var main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(main, 1);
            root.Children.Add(main);

            UIElement header = BuildHeader();
            Grid.SetRow(header, 0);
            main.Children.Add(header);

            var pagesHost = new Grid();
            pagesHost.Margin = new Thickness(28, 6, 28, 18);
            _pages[0] = BuildDiscoverPage();
            _pages[1] = BuildEssentialsPage();
            _pages[2] = BuildInstalledPage();
            _pages[3] = BuildPacksPage();
            _pages[4] = BuildProgressPage();
            foreach (Grid page in _pages) pagesHost.Children.Add(page);
            Grid.SetRow(pagesHost, 1);
            main.Children.Add(pagesHost);

            UIElement footer = BuildFooter();
            Grid.SetRow(footer, 2);
            main.Children.Add(footer);
        }

        private UIElement BuildSidebar()
        {
            var border = new Border();
            border.Background = Palette.Sidebar;
            border.BorderBrush = Palette.Border;
            border.BorderThickness = new Thickness(0, 0, 1, 0);

            var dock = new DockPanel();
            dock.Margin = new Thickness(20, 22, 20, 18);
            border.Child = dock;

            var brand = new StackPanel();
            brand.Orientation = Orientation.Horizontal;
            var logo = new Image();
            logo.Width = 48;
            logo.Height = 48;
            logo.VerticalAlignment = VerticalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            try { logo.Source = LoadImage("InstallNest.Resources.logo.png"); } catch { }
            brand.Children.Add(logo);
            var brandTexts = new StackPanel();
            brandTexts.Margin = new Thickness(13, 0, 0, 0);
            brandTexts.VerticalAlignment = VerticalAlignment.Center;
            var nameRow = new StackPanel();
            nameRow.Orientation = Orientation.Horizontal;
            var name = Ui.Text("InstallNest", 20, Palette.TextPrimary, true);
            name.FontFamily = Ui.FontDisplay;
            nameRow.Children.Add(name);
            var betaLabel = Ui.Text("BETA", 9.5, Palette.Amber, true);
            Border beta = Ui.Badge(betaLabel, Palette.AmberSoftBg, Palette.AmberSoftBorder);
            beta.Margin = new Thickness(9, 0, 0, 0);
            beta.Padding = new Thickness(7, 2, 7, 3);
            nameRow.Children.Add(beta);
            brandTexts.Children.Add(nameRow);
            brandTexts.Children.Add(T("por AkkuWorld 🪺", "by AkkuWorld 🪺", 12, Palette.TextMuted, false));
            brand.Children.Add(brandTexts);
            DockPanel.SetDock(brand, Dock.Top);
            dock.Children.Add(brand);

            // Abajo: selección + instalar, donaciones, versión con ⟳
            var bottom = new StackPanel();

            var selectionCard = new Border();
            selectionCard.Background = Palette.Surface;
            selectionCard.BorderBrush = Palette.Border;
            selectionCard.BorderThickness = new Thickness(1);
            selectionCard.CornerRadius = new CornerRadius(14);
            selectionCard.Padding = new Thickness(16, 14, 16, 14);
            selectionCard.Margin = new Thickness(0, 0, 0, 12);
            var selTexts = new StackPanel();
            _selectedCount = Ui.Text("", 13.5, Palette.TextPrimary, true);
            selTexts.Children.Add(_selectedCount);
            _clearSelectionButton = new ModernButton("", "", ButtonKind.Secondary);
            _clearSelectionButton.Height = 36;
            _clearSelectionButton.FontSize = 12.5;
            _clearSelectionButton.Margin = new Thickness(0, 11, 0, 0);
            LocBtn(_clearSelectionButton, "Quitar selección", "Clear selection");
            _clearSelectionButton.Click += delegate { ClearSelection(); };
            selTexts.Children.Add(_clearSelectionButton);
            _installSelectedButton = new ModernButton("", "", ButtonKind.Primary);
            _installSelectedButton.Height = 40;
            _installSelectedButton.FontSize = 13.5;
            _installSelectedButton.Margin = new Thickness(0, 8, 0, 0);
            LocBtn(_installSelectedButton, "Instalar seleccionadas", "Install selected");
            _installSelectedButton.Click += delegate
            { RunBatch(new List<CatalogApp>(_selected.Values), AppAction.Install, false); };
            selTexts.Children.Add(_installSelectedButton);
            _simulateButton = new ModernButton("", "", ButtonKind.Secondary);
            _simulateButton.Height = 36;
            _simulateButton.FontSize = 12.5;
            _simulateButton.Margin = new Thickness(0, 8, 0, 0);
            LocBtn(_simulateButton, "Simular sin instalar", "Simulate without installing");
            _simulateButton.Click += delegate
            { RunBatch(new List<CatalogApp>(_selected.Values), AppAction.Install, true); };
            selTexts.Children.Add(_simulateButton);
            selectionCard.Child = selTexts;
            bottom.Children.Add(selectionCard);

            var donateCard = new Border();
            donateCard.Background = Palette.VioletSoftBg;
            donateCard.BorderBrush = Palette.VioletSoftBorder;
            donateCard.BorderThickness = new Thickness(1);
            donateCard.CornerRadius = new CornerRadius(14);
            donateCard.Padding = new Thickness(16, 14, 16, 14);
            var donateTexts = new StackPanel();
            donateTexts.Children.Add(T("Gratis, sin cuentas", "Free, no accounts", 13.5, Palette.TextPrimary, true));
            var donateText = T("Si te sirve, toda donación es bienvenida y nos ayuda a seguir creando apps útiles.",
                               "If it helps you, every donation is welcome and helps us keep making useful apps.",
                               12, Palette.TextSecondary, false);
            donateText.TextWrapping = TextWrapping.Wrap;
            donateText.Margin = new Thickness(0, 5, 0, 12);
            donateText.LineHeight = 17;
            donateTexts.Children.Add(donateText);
            var donate = new ModernButton("", "", ButtonKind.Tinted);
            donate.Height = 38;
            donate.FontSize = 13;
            LocBtn(donate, "Apoya InstallNest", "Support InstallNest");
            ToolTipService.SetToolTip(donate, "PayPal · paypal.me/akkuworld");
            donate.Click += delegate { OpenUrl(DonationUrl); };
            donateTexts.Children.Add(donate);
            donateCard.Child = donateTexts;
            bottom.Children.Add(donateCard);

            bottom.Children.Add(BuildVersionRow());
            DockPanel.SetDock(bottom, Dock.Bottom);
            dock.Children.Add(bottom);

            var nav = new StackPanel();
            nav.Margin = new Thickness(0, 30, 0, 0);
            _nav[0] = MakeNav("1", "Descubrir", "Discover",
                "Todo el catálogo winget", "The full winget catalog", 0);
            _nav[1] = MakeNav("2", "Esenciales", "Essentials",
                "Para estrenar equipo", "For a brand-new computer", 1);
            _nav[2] = MakeNav("3", "Mis aplicaciones", "My apps",
                "Actualizar o desinstalar", "Update or uninstall", 2);
            _nav[3] = MakeNav("4", "Packs", "Packs",
                "Tu lista, en un archivo", "Your list, in one file", 3);
            foreach (NavItem item in _nav) nav.Children.Add(item);

            var hint = T("Sin cuentas ni publicidad: tu selección vive en tu equipo.",
                         "No accounts, no ads: your selection lives on your computer.",
                         12, Palette.TextMuted, false);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.LineHeight = 17;
            hint.Margin = new Thickness(4, 18, 4, 0);
            nav.Children.Add(hint);
            dock.Children.Add(nav);

            return border;
        }

        private NavItem MakeNav(string step, string titleEs, string titleEn,
                                string subEs, string subEn, int page)
        {
            var item = new NavItem(step, L.T(titleEs, titleEn), L.T(subEs, subEn));
            _loc.Add(delegate { item.SetTexts(L.T(titleEs, titleEn), L.T(subEs, subEn)); });
            item.Click += delegate { ShowPage(page); };
            return item;
        }

        // ---------- Auto-actualización desde GitHub ----------

        private UIElement BuildVersionRow()
        {
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Center;
            row.Margin = new Thickness(0, 14, 0, 0);

            _updateIcon = new TextBlock();
            _updateIcon.Text = "⟳";
            _updateIcon.FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI");
            _updateIcon.FontSize = 15;
            _updateIcon.Foreground = Palette.VioletBright;
            _updateIcon.HorizontalAlignment = HorizontalAlignment.Center;
            _updateIcon.VerticalAlignment = VerticalAlignment.Center;
            _updateSpin = new RotateTransform(0);
            _updateIcon.RenderTransform = _updateSpin;
            _updateIcon.RenderTransformOrigin = new Point(0.5, 0.5);

            _updateButton = new Button();
            _updateButton.Width = 28;
            _updateButton.Height = 28;
            _updateButton.Padding = new Thickness(0);
            _updateButton.Background = Palette.Transparent;
            _updateButton.BorderBrush = Palette.Transparent;
            _updateButton.BorderThickness = new Thickness(1);
            _updateButton.Template = Ui.ButtonTemplate;
            _updateButton.Cursor = Cursors.Hand;
            _updateButton.FocusVisualStyle = null;
            _updateButton.VerticalAlignment = VerticalAlignment.Center;
            _updateButton.Content = _updateIcon;
            _loc.Add(delegate
            {
                ToolTipService.SetToolTip(_updateButton,
                    L.T("Buscar actualizaciones", "Check for updates"));
            });
            ToolTipService.SetToolTip(_updateButton,
                L.T("Buscar actualizaciones", "Check for updates"));
            _updateButton.MouseEnter += delegate
            {
                if (_updating) return;
                _updateButton.Background = Palette.VioletSoftBg;
                _updateButton.BorderBrush = Palette.VioletSoftBorder;
            };
            _updateButton.MouseLeave += delegate
            {
                _updateButton.Background = Palette.Transparent;
                _updateButton.BorderBrush = Palette.Transparent;
            };
            _updateButton.Click += delegate { CheckForUpdates(); };
            row.Children.Add(_updateButton);

            var version = Ui.Text("InstallNest 0.1.0 beta", 11, Palette.TextMuted, false);
            version.VerticalAlignment = VerticalAlignment.Center;
            version.Margin = new Thickness(7, 0, 0, 0);
            row.Children.Add(version);
            return row;
        }

        private void SetUpdateSpinning(bool spinning)
        {
            if (spinning)
            {
                if (_updateTimer == null)
                {
                    _updateTimer = new DispatcherTimer();
                    _updateTimer.Interval = TimeSpan.FromMilliseconds(30);
                    _updateTimer.Tick += delegate
                    { _updateSpin.Angle = (_updateSpin.Angle + 12) % 360; };
                }
                _updateTimer.Start();
            }
            else
            {
                if (_updateTimer != null) _updateTimer.Stop();
                if (_updateSpin != null) _updateSpin.Angle = 0;
            }
            if (_updateButton != null) _updateButton.IsEnabled = !spinning;
        }

        private void CheckForUpdates()
        {
            if (_updating) return;
            if (_busy)
            {
                MessageBox.Show(this,
                    L.T("Espera a que termine lo que está en curso y vuelve a intentarlo.",
                        "Wait for the current task to finish and try again."),
                    "InstallNest", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _updating = true;
            _busy = true;
            SetUpdateSpinning(true);
            Task.Factory.StartNew(delegate { return Updater.CheckForUpdate(); })
                .ContinueWith(delegate(Task<UpdateInfo> task)
                {
                    if (task.IsFaulted || task.Result == null)
                    {
                        FinishUpdateCheck();
                        MessageBox.Show(this,
                            L.T("No se pudo buscar actualizaciones. Revisa tu conexión a internet e inténtalo de nuevo.",
                                "Could not check for updates. Check your internet connection and try again."),
                            "InstallNest", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    UpdateInfo info = task.Result;
                    if (info.Status == UpdateCheckStatus.UpToDate)
                    {
                        FinishUpdateCheck();
                        MessageBox.Show(this,
                            L.T("Ya tienes la última versión (InstallNest " + info.CurrentVersion + " beta).",
                                "You already have the latest version (InstallNest " + info.CurrentVersion + " beta)."),
                            "InstallNest", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else if (info.Status == UpdateCheckStatus.NoReleases)
                    {
                        FinishUpdateCheck();
                        MessageBox.Show(this,
                            L.T("Aún no hay versiones publicadas en GitHub. Cuando publiquemos la primera, este botón te actualizará solo.",
                                "There are no published versions on GitHub yet. Once we publish the first one, this button will update you automatically."),
                            "InstallNest", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else if (info.Status == UpdateCheckStatus.Error)
                    {
                        FinishUpdateCheck();
                        MessageBox.Show(this,
                            L.T("No se pudo buscar actualizaciones. Revisa tu conexión a internet e inténtalo de nuevo.",
                                "Could not check for updates. Check your internet connection and try again.")
                            + (string.IsNullOrEmpty(info.ErrorMessage) ? "" : "\n\n" + info.ErrorMessage),
                            "InstallNest", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    else
                    {
                        string notes = (info.Notes ?? "").Trim();
                        if (notes.Length > 600) notes = notes.Substring(0, 600) + "…";
                        string message = L.T(
                            "Hay una versión nueva: InstallNest " + info.LatestVersion + " beta"
                            + " (tienes la " + info.CurrentVersion + ").",
                            "A new version is available: InstallNest " + info.LatestVersion + " beta"
                            + " (you have " + info.CurrentVersion + ").");
                        if (notes.Length > 0) message += "\n\n" + notes;
                        message += L.T(
                            "\n\n¿Descargarla e instalarla ahora? La app se reiniciará sola y Windows puede pedir el aviso de administrador.",
                            "\n\nDownload and install it now? The app will restart by itself and Windows may show the administrator prompt.");
                        MessageBoxResult answer = MessageBox.Show(this, message, "InstallNest",
                            MessageBoxButton.YesNo, MessageBoxImage.Question);
                        if (answer != MessageBoxResult.Yes)
                        {
                            FinishUpdateCheck();
                            return;
                        }
                        DownloadAndApplyUpdate(info);
                    }
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void DownloadAndApplyUpdate(UpdateInfo info)
        {
            Task.Factory.StartNew(delegate { return Updater.DownloadUpdate(info); })
                .ContinueWith(delegate(Task<string> task)
                {
                    if (task.IsFaulted)
                    {
                        FinishUpdateCheck();
                        Exception ex = task.Exception == null ? null
                            : task.Exception.GetBaseException();
                        MessageBox.Show(this,
                            L.T("No se pudo descargar la actualización. Sigues con tu versión actual.",
                                "The update could not be downloaded. You are still on your current version.")
                            + (ex == null ? "" : "\n\n" + ex.Message),
                            "InstallNest", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    try { Updater.ApplyUpdateAndRelaunch(task.Result); }
                    catch (Exception ex)
                    {
                        FinishUpdateCheck();
                        MessageBox.Show(this, ex.Message, "InstallNest",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    Close();
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void FinishUpdateCheck()
        {
            _updating = false;
            _busy = false;
            SetUpdateSpinning(false);
        }

        private UIElement BuildHeader()
        {
            var grid = new Grid();
            grid.Margin = new Thickness(28, 24, 28, 14);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titles = new StackPanel();
            _pageTitle = Ui.Text("", 25, Palette.TextPrimary, true);
            _pageTitle.FontFamily = Ui.FontDisplay;
            titles.Children.Add(_pageTitle);
            _pageSubtitle = Ui.Text("", 13, Palette.TextSecondary, false);
            _pageSubtitle.Margin = new Thickness(0, 3, 0, 0);
            titles.Children.Add(_pageSubtitle);
            Grid.SetColumn(titles, 0);
            grid.Children.Add(titles);

            if (Program.Simulate)
            {
                var simLabel = T("MODO SIMULACIÓN", "SIMULATION MODE", 11, Palette.Amber, true);
                Border sim = Ui.Badge(simLabel, Palette.AmberSoftBg, Palette.AmberSoftBorder);
                sim.Margin = new Thickness(0, 0, 14, 0);
                ToolTipService.SetToolTip(sim, L.T("Datos de ejemplo: no se instala nada real.",
                                                   "Sample data: nothing real is installed."));
                Grid.SetColumn(sim, 1);
                grid.Children.Add(sim);
            }

            _langToggle = new LanguageToggle();
            _langToggle.Changed += OnLanguageChanged;
            ToolTipService.SetToolTip(_langToggle, "Idioma / Language");
            Grid.SetColumn(_langToggle, 2);
            grid.Children.Add(_langToggle);
            return grid;
        }

        private UIElement BuildFooter()
        {
            var border = new Border();
            border.BorderBrush = Palette.Border;
            border.BorderThickness = new Thickness(0, 1, 0, 0);
            border.Background = Palette.Sidebar;
            border.Padding = new Thickness(28, 11, 28, 11);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            border.Child = grid;

            _statusDot = new Border();
            _statusDot.Width = 9;
            _statusDot.Height = 9;
            _statusDot.CornerRadius = new CornerRadius(5);
            _statusDot.Background = Palette.Violet;
            _statusDot.VerticalAlignment = VerticalAlignment.Center;
            _statusDot.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(_statusDot, 0);
            grid.Children.Add(_statusDot);

            _statusText = Ui.Text("", 12.5, Palette.TextSecondary, false);
            _statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_statusText, 1);
            grid.Children.Add(_statusText);
            SetStatus(delegate { return L.T("Listo.", "Ready."); });

            _progress = new ProgressBar();
            _progress.Width = 240;
            _progress.Height = 6;
            _progress.Margin = new Thickness(18, 0, 0, 0);
            _progress.Minimum = 0;
            _progress.Maximum = 100;
            _progress.Visibility = Visibility.Collapsed;
            _progress.Background = Palette.Solid("#211A33");
            _progress.Foreground = Palette.Violet;
            _progress.BorderThickness = new Thickness(0);
            Grid.SetColumn(_progress, 2);
            grid.Children.Add(_progress);
            return border;
        }

        private void ShowPage(int page)
        {
            _page = page;
            for (int i = 0; i < _pages.Length; i++)
                _pages[i].Visibility = i == page ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < _nav.Length; i++)
                _nav[i].SetActive(i == page);

            string[] titleEs = { "Descubrir", "Esenciales", "Mis aplicaciones", "Packs", "Instalando" };
            string[] titleEn = { "Discover", "Essentials", "My apps", "Packs", "Installing" };
            string[] subEs = {
                "Todo el catálogo de winget en una lista: baja, filtra escribiendo y marca lo que quieras.",
                "Una selección cuidada para un equipo nuevo. Marca y a instalar.",
                "Lo que ya tienes: actualízalo o desinstálalo sin consolas.",
                "Guarda tu selección en un archivo .appnest, sin cuentas. Compatible con AppNest.",
                "Una a una, con su estado. Puedes detenerlo cuando quieras." };
            string[] subEn = {
                "The full winget catalog in one list: scroll, filter as you type, tick what you want.",
                "A curated selection for a new computer. Tick and install.",
                "What you already have: update or uninstall it, no consoles.",
                "Save your selection to an .appnest file, no accounts. Compatible with AppNest.",
                "One by one, with their status. You can stop it anytime." };
            _pageTitle.Text = L.T(titleEs[page], titleEn[page]);
            _pageSubtitle.Text = L.T(subEs[page], subEn[page]);
        }

        // ---------- Páginas ----------

        private static ScrollViewer Scroller(UIElement child)
        {
            var sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.Content = child;
            return sv;
        }

        private TextBox SearchBox(out TextBlock hint, string hintEs, string hintEn)
        {
            var grid = new Grid();
            var box = new TextBox();
            box.Height = 42;
            box.FontSize = 14;
            box.FontFamily = Ui.FontBody;
            box.Background = Palette.Input;
            box.BorderBrush = Palette.BorderStrong;
            box.BorderThickness = new Thickness(1);
            box.Foreground = Palette.TextPrimary;
            box.CaretBrush = Palette.VioletBright;
            box.Padding = new Thickness(14, 9, 14, 9);
            box.VerticalContentAlignment = VerticalAlignment.Center;
            grid.Children.Add(box);
            hint = T(hintEs, hintEn, 14, Palette.TextMuted, false);
            hint.Margin = new Thickness(15, 0, 0, 0);
            hint.IsHitTestVisible = false;
            grid.Children.Add(hint);
            TextBlock h = hint;
            box.TextChanged += delegate { h.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            // El Grid se devuelve envuelto: guardamos la caja en Tag del hint.
            hint.Tag = grid;
            box.Tag = grid;
            return box;
        }

        private Grid BuildDiscoverPage()
        {
            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var searchRow = new Grid();
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _searchBox = SearchBox(out _searchHint,
                "Filtrar el catálogo… (ej.: vlc, chrome, spotify)",
                "Filter the catalog… (e.g. vlc, chrome, spotify)");
            Grid.SetColumn((UIElement)_searchBox.Tag, 0);
            searchRow.Children.Add((UIElement)_searchBox.Tag);
            var refreshButton = new ModernButton("", "", ButtonKind.Secondary);
            refreshButton.Height = 42;
            refreshButton.FontSize = 13.5;
            refreshButton.Padding = new Thickness(20, 0, 20, 0);
            refreshButton.Margin = new Thickness(12, 0, 0, 0);
            LocBtn(refreshButton, "Actualizar catálogo", "Refresh catalog");
            refreshButton.Click += delegate { LoadCatalogAsync(true); };
            Grid.SetColumn(refreshButton, 1);
            searchRow.Children.Add(refreshButton);
            _filterTimer = new DispatcherTimer();
            _filterTimer.Interval = TimeSpan.FromMilliseconds(120);
            _filterTimer.Tick += delegate { _filterTimer.Stop(); ApplyFilter(true); };
            _searchBox.TextChanged += delegate
            {
                _filterTimer.Stop();
                _filterTimer.Start();
            };
            _searchBox.KeyDown += delegate(object s, KeyEventArgs e)
            { if (e.Key == Key.Enter) { _filterTimer.Stop(); ApplyFilter(true); } };
            Grid.SetRow(searchRow, 0);
            page.Children.Add(searchRow);

            var warning = new Border();
            warning.Background = Palette.AmberSoftBg;
            warning.BorderBrush = Palette.AmberSoftBorder;
            warning.BorderThickness = new Thickness(1);
            warning.CornerRadius = new CornerRadius(12);
            warning.Padding = new Thickness(14, 10, 14, 10);
            warning.Margin = new Thickness(0, 14, 0, 0);
            var warningText = T(
                "⚠️ El catálogo de winget lo mantiene la comunidad: revisa siempre el ID y el editor exactos antes de instalar. InstallNest no aloja instaladores; descarga winget desde la fuente indicada.",
                "⚠️ The winget catalog is community-maintained: always check the exact ID and publisher before installing. InstallNest hosts no installers; winget downloads from the listed source.",
                12.5, Palette.TextSecondary, false);
            warningText.TextWrapping = TextWrapping.Wrap;
            warningText.LineHeight = 18;
            warning.Child = warningText;
            Grid.SetRow(warning, 1);
            page.Children.Add(warning);

            _resultsSummary = Ui.Text("", 12.5, Palette.TextMuted, false);
            _resultsSummary.Margin = new Thickness(2, 14, 0, 10);
            Grid.SetRow(_resultsSummary, 2);
            page.Children.Add(_resultsSummary);
            _resultsSummaryFn = delegate
            {
                if (_catalogLoading)
                    return L.T("Cargando todo el catálogo de winget… la primera vez puede tardar un poco (se descarga el índice oficial y queda en caché).",
                               "Loading the full winget catalog… the first time can take a while (the official index downloads and stays cached).");
                if (_catalogError.Length > 0) return _catalogError;
                string total = _catalog.Count.ToString("N0");
                string shown = _filteredCount.ToString("N0");
                string cache = _catalogFromCache
                    ? L.T(" · desde la caché local", " · from local cache") : "";
                if (_filteredCount == _catalog.Count)
                    return total + L.T(" aplicaciones en el catálogo · baja para verlas todas, escribe para filtrar.",
                                       " apps in the catalog · scroll to see them all, type to filter.") + cache;
                return shown + L.T(" de ", " of ") + total
                    + L.T(" aplicaciones · marca las que quieras y pulsa «Instalar seleccionadas».",
                          " apps · tick the ones you want and press “Install selected”.") + cache;
            };

            // Lista virtualizada: 17.000+ filas sin congelar la ventana,
            // scroll infinito y suave (reciclado de contenedores).
            _resultsList = new ListBox();
            _resultsList.Background = Palette.Transparent;
            _resultsList.BorderThickness = new Thickness(0);
            _resultsList.Padding = new Thickness(0, 0, 4, 0);
            _resultsList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(_resultsList, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_resultsList, ScrollBarVisibility.Auto);
            ScrollViewer.SetCanContentScroll(_resultsList, true);
            VirtualizingStackPanel.SetIsVirtualizing(_resultsList, true);
            VirtualizingStackPanel.SetVirtualizationMode(_resultsList, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(_resultsList, ScrollUnit.Pixel);
            _resultsList.ItemContainerStyle = Ui.ListItemStyle;
            _resultsList.ItemTemplate = CatalogRowTemplate();
            Grid.SetRow(_resultsList, 3);
            page.Children.Add(_resultsList);

            _resultsEmpty = EmptyText(
                "Ninguna aplicación coincide con ese filtro. Prueba con otro nombre, ID o editor.",
                "No app matches that filter. Try another name, ID or publisher.");
            _resultsEmpty.Visibility = Visibility.Collapsed;
            Grid.SetRow(_resultsEmpty, 3);
            page.Children.Add(_resultsEmpty);
            return page;
        }

        /// <summary>
        /// Fila del catálogo para la lista virtualizada (bindings).
        /// Construida en código, sin XamlReader ni StaticResource: en una versión anterior
        /// la plantilla XAML con {StaticResource CheckBoxTemplate} parseada
        /// suelta no resolvía el recurso al crear la ventana y la app se
        /// cerraba al abrir con un error. Aquí la plantilla del checkbox
        /// se asigna directamente.
        /// </summary>
        private DataTemplate CatalogRowTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, Palette.Solid("#191423"));
            border.SetBinding(Border.BorderBrushProperty, new Binding("RowBorder"));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(13));
            border.SetValue(Border.PaddingProperty, new Thickness(14, 11, 14, 11));

            var grid = new FrameworkElementFactory(typeof(Grid));
            var colCheck = new FrameworkElementFactory(typeof(ColumnDefinition));
            colCheck.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            var colText = new FrameworkElementFactory(typeof(ColumnDefinition));
            colText.SetValue(ColumnDefinition.WidthProperty,
                new GridLength(1, GridUnitType.Star));
            var colBadge = new FrameworkElementFactory(typeof(ColumnDefinition));
            colBadge.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            grid.AppendChild(colCheck);
            grid.AppendChild(colText);
            grid.AppendChild(colBadge);

            var check = new FrameworkElementFactory(typeof(CheckBox));
            check.SetValue(Grid.ColumnProperty, 0);
            check.SetValue(CheckBox.TemplateProperty, Ui.CheckBoxTemplate);
            check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new Binding("IsSelected") { Mode = BindingMode.TwoWay });
            check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            check.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 12, 0));
            grid.AppendChild(check);

            var texts = new FrameworkElementFactory(typeof(StackPanel));
            texts.SetValue(Grid.ColumnProperty, 1);
            texts.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            name.SetValue(TextBlock.FontSizeProperty, 14.5);
            name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            name.SetValue(TextBlock.ForegroundProperty, Palette.Solid("#F1EDFA"));
            name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            texts.AppendChild(name);
            var meta = new FrameworkElementFactory(typeof(TextBlock));
            meta.SetBinding(TextBlock.TextProperty, new Binding("MetaText"));
            meta.SetValue(TextBlock.FontSizeProperty, 12.0);
            meta.SetValue(TextBlock.ForegroundProperty, Palette.Solid("#83779E"));
            meta.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            meta.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
            texts.AppendChild(meta);
            grid.AppendChild(texts);

            var badge = new FrameworkElementFactory(typeof(Border));
            badge.SetValue(Grid.ColumnProperty, 2);
            badge.SetBinding(Border.BackgroundProperty, new Binding("BadgeBackground"));
            badge.SetBinding(Border.BorderBrushProperty, new Binding("BadgeBorder"));
            badge.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(999));
            badge.SetValue(Border.PaddingProperty, new Thickness(10, 3, 10, 4));
            badge.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 0, 0));
            badge.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var state = new FrameworkElementFactory(typeof(TextBlock));
            state.SetBinding(TextBlock.TextProperty, new Binding("StateText"));
            state.SetValue(TextBlock.FontSizeProperty, 11.5);
            state.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            state.SetBinding(TextBlock.ForegroundProperty, new Binding("BadgeForeground"));
            badge.AppendChild(state);
            grid.AppendChild(badge);

            border.AppendChild(grid);
            var template = new DataTemplate();
            template.VisualTree = border;
            template.Seal();
            return template;
        }

        /// <summary>Filtro en vivo: al escribir quedan solo las que coinciden.</summary>
        private void ApplyFilter(bool resetScroll)
        {
            if (_resultsList == null) return;
            try { ApplyFilterCore(resetScroll); }
            catch (Exception ex) { Program.LogError("ApplyFilter", ex); }
        }

        private void ApplyFilterCore(bool resetScroll)
        {
            string query = _searchBox == null ? "" : _searchBox.Text;
            List<CatalogApp> filtered = WingetService.FilterCatalog(_catalog, query);
            _filteredCount = filtered.Count;
            _resultsList.ItemsSource = filtered;
            _resultsEmpty.Visibility =
                !_catalogLoading && _catalog.Count > 0 && filtered.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            if (resetScroll && filtered.Count > 0)
            {
                try { _resultsList.ScrollIntoView(filtered[0]); } catch { }
            }
            RefreshSummaries();
        }

        private void LoadCatalogAsync(bool forceRefresh)
        {
            if (_catalogLoading) return;
            _catalogLoading = true;
            _catalogError = "";
            RefreshSummaries();
            SetStatus(delegate
            {
                return L.T("Cargando todo el catálogo de winget…",
                           "Loading the full winget catalog…");
            });
            _progress.Visibility = Visibility.Visible;
            _progress.IsIndeterminate = true;
            Task.Factory.StartNew(delegate
            {
                return WingetService.CatalogAsync(forceRefresh, CancellationToken.None).Result;
            }).ContinueWith(delegate(Task<WingetService.SearchResult> task)
            {
              try
              {
                _catalogLoading = false;
                if (!_busy)
                {
                    _progress.IsIndeterminate = false;
                    _progress.Visibility = Visibility.Collapsed;
                }
                if (task.IsFaulted || task.Result == null)
                {
                    _catalogError = L.T(
                        "No se pudo cargar el catálogo. Pulsa «Actualizar catálogo» para reintentarlo.",
                        "The catalog could not be loaded. Press “Refresh catalog” to retry.");
                    SetStatus(delegate { return _catalogError; });
                }
                else
                {
                    _catalog = task.Result.Apps;
                    _catalogFromCache = task.Result.FromCache;
                    _catalogError = task.Result.Error ?? "";
                    _catalogById.Clear();
                    foreach (CatalogApp a in _catalog)
                    {
                        _catalogById[a.Id] = a;
                        AttachSelectionSync(a);
                    }
                    WingetService.ApplyInstalled(_catalog, _installedMap);
                    SyncSelection(_catalog);
                    int count = _catalog.Count;
                    bool cache = _catalogFromCache;
                    string error = _catalogError;
                    SetStatus(delegate
                    {
                        if (error.Length > 0) return error;
                        return count.ToString("N0")
                            + L.T(" aplicaciones en el catálogo", " apps in the catalog")
                            + (cache ? L.T(" (desde la caché local)", " (from local cache)") : "");
                    });
                }
                ApplyFilter(false);
                UpdateSelectionBar();
              }
              catch (Exception ex)
              {
                  // El catálogo falló: la app sigue abierta con el resto.
                  Program.LogError("LoadCatalogAsync", ex);
                  _catalogLoading = false;
                  _catalogError = L.T(
                      "No se pudo cargar el catálogo. Esenciales y Mis aplicaciones siguen disponibles; pulsa «Actualizar catálogo» para reintentarlo.",
                      "The catalog could not be loaded. Essentials and My apps are still available; press \u201cRefresh catalog\u201d to retry.");
                  try { SetStatus(delegate { return _catalogError; }); } catch { }
                  try { RefreshSummaries(); } catch { }
              }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>
        /// Mantiene la selección sincronizada entre Descubrir, Esenciales y
        /// Packs (misma app, objetos distintos según la página).
        /// </summary>
        private void AttachSelectionSync(CatalogApp app)
        {
            app.PropertyChanged += delegate(object sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (_syncingSelection || e.PropertyName != "IsSelected") return;
                _syncingSelection = true;
                try
                {
                    CatalogApp changed = (CatalogApp)sender;
                    if (changed.IsSelected) _selected[changed.Id] = changed;
                    else _selected.Remove(changed.Id);
                    CatalogApp other;
                    if (_catalogById.TryGetValue(changed.Id, out other)
                        && !object.ReferenceEquals(other, changed))
                        other.IsSelected = changed.IsSelected;
                    foreach (CatalogApp a in _essentials)
                        if (string.Equals(a.Id, changed.Id, StringComparison.OrdinalIgnoreCase)
                            && !object.ReferenceEquals(a, changed))
                            a.IsSelected = changed.IsSelected;
                    foreach (CatalogApp a in _packApps)
                        if (string.Equals(a.Id, changed.Id, StringComparison.OrdinalIgnoreCase)
                            && !object.ReferenceEquals(a, changed))
                            a.IsSelected = changed.IsSelected;
                    changed.Refresh();
                    UpdateSelectionBar();
                }
                finally { _syncingSelection = false; }
            };
        }

        private Grid BuildEssentialsPage()
        {
            var page = new Grid();
            _essentialsHost = new StackPanel();
            page.Children.Add(Scroller(_essentialsHost));
            return page;
        }

        private Grid BuildInstalledPage()
        {
            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _installedSearchBox = SearchBox(out _installedSearchHint,
                "Filtrar mis aplicaciones…", "Filter my apps…");
            Grid.SetColumn((UIElement)_installedSearchBox.Tag, 0);
            topRow.Children.Add((UIElement)_installedSearchBox.Tag);
            _installedSearchBox.TextChanged += delegate { RefreshInstalledRows(); };

            var upgradeAll = new ModernButton("", "", ButtonKind.Tinted);
            upgradeAll.Height = 42;
            upgradeAll.FontSize = 13;
            upgradeAll.Padding = new Thickness(18, 0, 18, 0);
            upgradeAll.Margin = new Thickness(12, 0, 0, 0);
            LocBtn(upgradeAll, "Actualizar todo", "Update all");
            upgradeAll.Click += delegate
            {
                var pending = new List<CatalogApp>();
                foreach (CatalogApp a in _installedMap.Values)
                    if (a.HasUpdate) pending.Add(a);
                if (pending.Count == 0)
                {
                    MessageBox.Show(this, L.T("Todo está al día.", "Everything is up to date."),
                        "InstallNest", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                RunBatch(pending, AppAction.Upgrade, false);
            };
            Grid.SetColumn(upgradeAll, 1);
            topRow.Children.Add(upgradeAll);

            var refresh = new ModernButton("", "", ButtonKind.Secondary);
            refresh.Height = 42;
            refresh.FontSize = 13;
            refresh.Padding = new Thickness(18, 0, 18, 0);
            refresh.Margin = new Thickness(10, 0, 0, 0);
            LocBtn(refresh, "Volver a mirar", "Rescan");
            refresh.Click += delegate { LoadInstalledAsync(); };
            Grid.SetColumn(refresh, 2);
            topRow.Children.Add(refresh);
            Grid.SetRow(topRow, 0);
            page.Children.Add(topRow);

            _installedSummary = Ui.Text("", 12.5, Palette.TextMuted, false);
            _installedSummary.Margin = new Thickness(2, 14, 0, 10);
            Grid.SetRow(_installedSummary, 1);
            page.Children.Add(_installedSummary);
            _installedSummaryFn = delegate
            {
                int updates = 0;
                foreach (CatalogApp a in _installedMap.Values) if (a.HasUpdate) updates++;
                return _installedMap.Count + L.T(" aplicaciones con winget · ", " apps via winget · ")
                    + (updates == 0
                        ? L.T("todo al día", "all up to date")
                        : updates + L.T(" con actualización disponible", " with an update available"));
            };

            _installedHost = new StackPanel();
            ScrollViewer sv = Scroller(_installedHost);
            Grid.SetRow(sv, 2);
            page.Children.Add(sv);
            return page;
        }

        private Grid BuildPacksPage()
        {
            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            var save = new ModernButton("", "", ButtonKind.Primary);
            save.Height = 42;
            save.FontSize = 13.5;
            save.Padding = new Thickness(20, 0, 20, 0);
            LocBtn(save, "Guardar selección como pack", "Save selection as pack");
            save.Click += delegate { SavePack(); };
            buttons.Children.Add(save);
            var open = new ModernButton("", "", ButtonKind.Secondary);
            open.Height = 42;
            open.FontSize = 13.5;
            open.Padding = new Thickness(20, 0, 20, 0);
            open.Margin = new Thickness(12, 0, 0, 0);
            LocBtn(open, "Abrir un pack…", "Open a pack…");
            open.Click += delegate { OpenPack(); };
            buttons.Children.Add(open);
            var installPack = new ModernButton("", "", ButtonKind.Tinted);
            installPack.Height = 42;
            installPack.FontSize = 13.5;
            installPack.Padding = new Thickness(20, 0, 20, 0);
            installPack.Margin = new Thickness(12, 0, 0, 0);
            LocBtn(installPack, "Instalar el pack", "Install the pack");
            installPack.Click += delegate
            {
                if (_packApps.Count == 0)
                {
                    MessageBox.Show(this, L.T("Primero abre un pack.", "Open a pack first."),
                        "InstallNest", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                RunBatch(new List<CatalogApp>(_packApps), AppAction.Install, false);
            };
            buttons.Children.Add(installPack);
            Grid.SetRow(buttons, 0);
            page.Children.Add(buttons);

            _packSummary = Ui.Text("", 12.5, Palette.TextMuted, false);
            _packSummary.TextWrapping = TextWrapping.Wrap;
            _packSummary.Margin = new Thickness(2, 14, 0, 10);
            Grid.SetRow(_packSummary, 1);
            page.Children.Add(_packSummary);
            _packSummaryFn = delegate
            {
                if (_packApps.Count == 0)
                    return L.T("Un pack es tu lista en un solo archivo .appnest, sin cuentas: compártelo o llévalo a otro equipo. También se restaura con AppNest, y una copia de AppNest se abre aquí.",
                               "A pack is your list in a single .appnest file, no accounts: share it or take it to another computer. It also restores with AppNest, and an AppNest backup opens here.");
                return (_packName.Length > 0 ? _packName + " · " : "")
                    + _packApps.Count + L.T(" aplicaciones en el pack.", " apps in the pack.");
            };

            _packHost = new StackPanel();
            ScrollViewer sv = Scroller(_packHost);
            Grid.SetRow(sv, 2);
            page.Children.Add(sv);
            return page;
        }

        private Grid BuildProgressPage()
        {
            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _progressTitle = Ui.Text("", 15, Palette.TextPrimary, true);
            Grid.SetColumn(_progressTitle, 0);
            top.Children.Add(_progressTitle);
            _cancelButton = new ModernButton("", "", ButtonKind.Secondary);
            _cancelButton.Height = 38;
            _cancelButton.FontSize = 13;
            _cancelButton.Padding = new Thickness(18, 0, 18, 0);
            LocBtn(_cancelButton, "Detener", "Stop");
            _cancelButton.Click += delegate { if (_cts != null) _cts.Cancel(); };
            Grid.SetColumn(_cancelButton, 1);
            top.Children.Add(_cancelButton);
            _backButton = new ModernButton("", "", ButtonKind.Primary);
            _backButton.Height = 38;
            _backButton.FontSize = 13;
            _backButton.Padding = new Thickness(18, 0, 18, 0);
            _backButton.Margin = new Thickness(10, 0, 0, 0);
            _backButton.Visibility = Visibility.Collapsed;
            LocBtn(_backButton, "Volver", "Back");
            _backButton.Click += delegate { ShowPage(0); };
            Grid.SetColumn(_backButton, 2);
            top.Children.Add(_backButton);
            Grid.SetRow(top, 0);
            page.Children.Add(top);

            var split = new Grid();
            split.Margin = new Thickness(0, 14, 0, 0);
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _progressHost = new StackPanel();
            ScrollViewer sv = Scroller(_progressHost);
            sv.Margin = new Thickness(0, 0, 14, 0);
            Grid.SetColumn(sv, 0);
            split.Children.Add(sv);
            _logBox = new TextBox();
            _logBox.IsReadOnly = true;
            _logBox.FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace");
            _logBox.FontSize = 11.5;
            _logBox.Background = Palette.Input;
            _logBox.BorderBrush = Palette.Border;
            _logBox.BorderThickness = new Thickness(1);
            _logBox.Foreground = Palette.TextSecondary;
            _logBox.Padding = new Thickness(12);
            _logBox.TextWrapping = TextWrapping.Wrap;
            _logBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Grid.SetColumn(_logBox, 1);
            split.Children.Add(_logBox);
            Grid.SetRow(split, 1);
            page.Children.Add(split);
            return page;
        }

        // ---------- Filas ----------

        private Border AppRow(CatalogApp app, bool showActions)
        {
            var card = new Border();
            card.Background = Palette.Surface;
            card.BorderBrush = app.IsSelected ? Palette.VioletSoftBorder : Palette.Border;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(13);
            card.Padding = new Thickness(14, 11, 14, 11);
            card.Margin = new Thickness(0, 0, 0, 9);
            card.Effect = Palette.SoftShadow;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var check = new CheckBox();
            check.Template = Ui.CheckBoxTemplate;
            check.IsChecked = app.IsSelected;
            check.VerticalAlignment = VerticalAlignment.Center;
            check.Margin = new Thickness(0, 0, 12, 0);
            check.Click += delegate
            {
                app.IsSelected = check.IsChecked == true;
                if (app.IsSelected) _selected[app.Id] = app;
                else _selected.Remove(app.Id);
                card.BorderBrush = app.IsSelected ? Palette.VioletSoftBorder : Palette.Border;
                UpdateSelectionBar();
            };
            Grid.SetColumn(check, 0);
            grid.Children.Add(check);

            var texts = new StackPanel();
            texts.VerticalAlignment = VerticalAlignment.Center;
            var name = Ui.Text(app.Name, 14.5, Palette.TextPrimary, true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(name);
            string meta = app.Publisher + " · " + app.Id
                + (app.VersionText.Length > 0 ? " · " + app.VersionText : "")
                + " · " + app.Source;
            var metaText = Ui.Text(meta, 12, Palette.TextMuted, false);
            metaText.TextTrimming = TextTrimming.CharacterEllipsis;
            metaText.Margin = new Thickness(0, 2, 0, 0);
            texts.Children.Add(metaText);
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);

            Brush badgeBg = Palette.SurfaceAlt, badgeBorder = Palette.Border, badgeFg = Palette.TextSecondary;
            if (app.HasUpdate) { badgeBg = Palette.AmberSoftBg; badgeBorder = Palette.AmberSoftBorder; badgeFg = Palette.Amber; }
            else if (app.IsInstalled || app.Status == RowStatus.Done || app.Status == RowStatus.Already)
            { badgeBg = Palette.VioletSoftBg; badgeBorder = Palette.VioletSoftBorder; badgeFg = Palette.VioletBright; }
            else if (app.Status == RowStatus.Failed)
            { badgeBg = Palette.Solid("#2E1420"); badgeBorder = Palette.Solid("#5B2138"); badgeFg = Palette.Rose; }
            var stateLabel = Ui.Text(app.StateText, 11.5, badgeFg, true);
            Border badge = Ui.Badge(stateLabel, badgeBg, badgeBorder);
            badge.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            if (showActions && app.IsInstalled)
            {
                var actions = new StackPanel();
                actions.Orientation = Orientation.Horizontal;
                actions.Margin = new Thickness(12, 0, 0, 0);
                actions.VerticalAlignment = VerticalAlignment.Center;
                if (app.HasUpdate)
                {
                    var up = new ModernButton("", "", ButtonKind.Tinted);
                    up.Height = 34;
                    up.FontSize = 12;
                    up.Padding = new Thickness(13, 0, 13, 0);
                    LocBtn(up, "Actualizar", "Update");
                    CatalogApp captured = app;
                    up.Click += delegate
                    { RunBatch(new List<CatalogApp> { captured }, AppAction.Upgrade, false); };
                    actions.Children.Add(up);
                }
                var un = new ModernButton("", "", ButtonKind.Secondary);
                un.Height = 34;
                un.FontSize = 12;
                un.Padding = new Thickness(13, 0, 13, 0);
                un.Margin = new Thickness(8, 0, 0, 0);
                LocBtn(un, "Desinstalar", "Uninstall");
                CatalogApp captured2 = app;
                un.Click += delegate
                { RunBatch(new List<CatalogApp> { captured2 }, AppAction.Uninstall, false); };
                actions.Children.Add(un);
                Grid.SetColumn(actions, 3);
                grid.Children.Add(actions);
            }

            card.Child = grid;
            return card;
        }

        private TextBlock EmptyText(string es, string en)
        {
            var tb = T(es, en, 13.5, Palette.TextMuted, false);
            tb.TextWrapping = TextWrapping.Wrap;
            tb.Margin = new Thickness(4, 18, 4, 0);
            tb.LineHeight = 20;
            return tb;
        }

        private void RefreshAllRows()
        {
            ApplyFilter(false);
            RefreshEssentialsRows();
            RefreshInstalledRows();
            RefreshPackRows();
        }

        private void RefreshEssentialsRows()
        {
            if (_essentialsHost == null) return;
            _essentialsHost.Children.Clear();
            string lastCategory = null;
            foreach (CatalogApp a in _essentials)
            {
                if (a.Category != lastCategory)
                {
                    lastCategory = a.Category;
                    var head = Ui.Text(lastCategory, 13, Palette.VioletBright, true);
                    head.Margin = new Thickness(2, 14, 0, 9);
                    _essentialsHost.Children.Add(head);
                }
                _essentialsHost.Children.Add(AppRow(a, true));
            }
        }

        private void RefreshInstalledRows()
        {
            if (_installedHost == null) return;
            _installedHost.Children.Clear();
            string q = _installedSearchBox == null ? "" : _installedSearchBox.Text.Trim();
            var list = new List<CatalogApp>(_installedMap.Values);
            list.Sort(delegate(CatalogApp a, CatalogApp b)
            {
                int u = (b.HasUpdate ? 1 : 0) - (a.HasUpdate ? 1 : 0);
                return u != 0 ? u : StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });
            int shown = 0;
            foreach (CatalogApp a in list)
            {
                if (q.Length > 0
                    && a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && a.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                _installedHost.Children.Add(AppRow(a, true));
                shown++;
            }
            if (shown == 0)
                _installedHost.Children.Add(EmptyText(
                    "winget no reconoce ninguna aplicación instalada, o el filtro no coincide con ninguna.",
                    "winget does not recognize any installed apps, or the filter matches none."));
        }

        private void RefreshPackRows()
        {
            if (_packHost == null) return;
            _packHost.Children.Clear();
            if (_packApps.Count == 0)
            {
                _packHost.Children.Add(EmptyText(
                    "Marca aplicaciones en Descubrir o Esenciales y guarda tu pack, o abre uno que te hayan pasado.",
                    "Tick apps in Discover or Essentials and save your pack, or open one someone shared with you."));
                return;
            }
            foreach (CatalogApp a in _packApps) _packHost.Children.Add(AppRow(a, true));
        }

        private void RefreshSummaries()
        {
            if (_resultsSummaryFn != null && _resultsSummary != null) _resultsSummary.Text = _resultsSummaryFn();
            if (_installedSummaryFn != null && _installedSummary != null) _installedSummary.Text = _installedSummaryFn();
            if (_packSummaryFn != null && _packSummary != null) _packSummary.Text = _packSummaryFn();
        }

        private void UpdateSelectionBar()
        {
            int n = _selected.Count;
            _selectedCount.Text = n == 0
                ? L.T("Nada seleccionado", "Nothing selected")
                : n + L.T(n == 1 ? " aplicación seleccionada" : " aplicaciones seleccionadas",
                          n == 1 ? " app selected" : " apps selected");
            _installSelectedButton.IsEnabled = n > 0 && !_busy;
            _simulateButton.IsEnabled = n > 0 && !_busy;
            if (_clearSelectionButton != null)
                _clearSelectionButton.IsEnabled = n > 0 && !_busy;
        }

        /// <summary>
        /// Desmarca de una vez todas las aplicaciones seleccionadas, en
        /// Descubrir, Esenciales, Packs y Mis aplicaciones. Solo limpia la
        /// selección: no borra packs guardados ni desinstala nada.
        /// </summary>
        private void ClearSelection()
        {
            if (_busy || _selected.Count == 0) return;
            _syncingSelection = true;
            try
            {
                _selected.Clear();
                ClearSelectedFlags(_catalog);
                ClearSelectedFlags(_essentials);
                ClearSelectedFlags(_packApps);
                ClearSelectedFlags(_installedMap.Values);
            }
            finally { _syncingSelection = false; }
            // Las filas de Esenciales/Packs/Mis aplicaciones se construyen a
            // mano (sin binding): se rehacen para reflejar los checkboxes.
            // Descubrir usa binding y no se toca, para no perder el scroll.
            RefreshEssentialsRows();
            RefreshInstalledRows();
            RefreshPackRows();
            UpdateSelectionBar();
        }

        private static void ClearSelectedFlags(IEnumerable<CatalogApp> apps)
        {
            foreach (CatalogApp app in apps)
            {
                if (!app.IsSelected) continue;
                app.IsSelected = false;
                app.Refresh();
            }
        }

        private void SyncSelection(IEnumerable<CatalogApp> apps)
        {
            foreach (CatalogApp a in apps)
            {
                CatalogApp sel;
                if (_selected.TryGetValue(a.Id, out sel) && !object.ReferenceEquals(sel, a))
                {
                    a.IsSelected = true;
                    _selected[a.Id] = a;
                }
                else if (a.IsSelected) _selected[a.Id] = a;
            }
        }

        // ---------- Datos ----------

        private void LoadInstalledAsync()
        {
            if (_busy) return;
            _busy = true;
            SetStatus(delegate { return L.T("Mirando qué tienes instalado…", "Checking what you have installed…"); });
            _progress.Visibility = Visibility.Visible;
            _progress.IsIndeterminate = true;
            Task.Factory.StartNew(delegate
            {
                return WingetService.InstalledAsync(CancellationToken.None).Result;
            }).ContinueWith(delegate(Task<Dictionary<string, CatalogApp>> task)
            {
              try
              {
                _busy = false;
                _progress.IsIndeterminate = false;
                _progress.Visibility = Visibility.Collapsed;
                if (!task.IsFaulted && task.Result != null)
                {
                    _installedMap = task.Result;
                    WingetService.ApplyInstalled(_essentials, _installedMap);
                    WingetService.ApplyInstalled(_catalog, _installedMap);
                    WingetService.ApplyInstalled(_packApps, _installedMap);
                    int updates = 0;
                    foreach (CatalogApp a in _installedMap.Values) if (a.HasUpdate) updates++;
                    int total = _installedMap.Count, up = updates;
                    SetStatus(delegate
                    {
                        return total + L.T(" aplicaciones reconocidas por winget", " apps recognized by winget")
                            + (up > 0 ? " · " + up + L.T(" con actualización", " with updates")
                                      : L.T(" · todo al día", " · all up to date"));
                    });
                }
                else
                {
                    SetStatus(delegate
                    {
                        return L.T("winget no respondió al mirar lo instalado. Revisa el Instalador de aplicaciones de Microsoft Store.",
                                   "winget did not respond when checking installed apps. Check Microsoft Store's App Installer.");
                    });
                }
                RefreshSummaries();
                RefreshAllRows();
                UpdateSelectionBar();
              }
              catch (Exception ex)
              {
                  Program.LogError("LoadInstalledAsync", ex);
                  _busy = false;
                  try
                  {
                      SetStatus(delegate
                      {
                          return L.T("winget no respondió al mirar lo instalado. Revisa el Instalador de aplicaciones de Microsoft Store.",
                                     "winget did not respond when checking installed apps. Check Microsoft Store's App Installer.");
                      });
                  }
                  catch { }
              }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------- Packs ----------

        private void SavePack()
        {
            if (_selected.Count == 0)
            {
                MessageBox.Show(this,
                    L.T("Marca primero las aplicaciones del pack en Descubrir o Esenciales.",
                        "Tick the pack's apps first in Discover or Essentials."),
                    "InstallNest", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dialog = new SaveFileDialog();
            dialog.Filter = L.T("Pack de aplicaciones (*.appnest)|*.appnest", "App pack (*.appnest)|*.appnest");
            dialog.FileName = "Pack-InstallNest_" + DateTime.Now.ToString("yyyy-MM-dd") + ".appnest";
            dialog.Title = L.T("Guardar pack", "Save pack");
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                PackService.SavePack(dialog.FileName, new List<CatalogApp>(_selected.Values),
                    Path.GetFileNameWithoutExtension(dialog.FileName));
                string path = dialog.FileName;
                SetStatus(delegate { return L.T("Pack guardado: ", "Pack saved: ") + path; });
                MessageBox.Show(this,
                    L.T("Pack guardado con ", "Pack saved with ") + _selected.Count
                    + L.T(" aplicaciones.\n\n", " apps.\n\n") + path
                    + L.T("\n\nSe abre con InstallNest y también se restaura con AppNest.",
                          "\n\nIt opens with InstallNest and also restores with AppNest."),
                    "InstallNest", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "InstallNest",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OpenPack()
        {
            var dialog = new OpenFileDialog();
            dialog.Filter = L.T("Pack o copia (*.appnest;*.appsdevuelta)|*.appnest;*.appsdevuelta|Todos los archivos (*.*)|*.*",
                                "Pack or backup (*.appnest;*.appsdevuelta)|*.appnest;*.appsdevuelta|All files (*.*)|*.*");
            dialog.Title = L.T("Abrir un pack", "Open a pack");
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                _packApps = PackService.LoadPack(dialog.FileName);
                foreach (CatalogApp a in _packApps) AttachSelectionSync(a);
                _packName = Path.GetFileName(dialog.FileName);
                WingetService.ApplyInstalled(_packApps, _installedMap);
                foreach (CatalogApp a in _packApps) _selected[a.Id] = a;
                RefreshSummaries();
                RefreshPackRows();
                UpdateSelectionBar();
                int count = _packApps.Count;
                SetStatus(delegate
                { return L.T("Pack abierto: ", "Pack opened: ") + count + L.T(" aplicaciones.", " apps."); });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "InstallNest",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ---------- Lote con progreso ----------

        private void RunBatch(List<CatalogApp> apps, AppAction action, bool simulate)
        {
            if (_busy || apps.Count == 0) return;
            if (!simulate && !Program.Simulate)
            {
                var names = new List<string>();
                foreach (CatalogApp a in apps)
                {
                    if (action == AppAction.Install && a.IsInstalled) continue;
                    names.Add("• " + a.Name + " (" + a.Id + ")");
                    if (names.Count >= 12) { names.Add("…"); break; }
                }
                string verbEs = action == AppAction.Install ? "instalar"
                              : action == AppAction.Upgrade ? "actualizar" : "desinstalar";
                string verbEn = action == AppAction.Install ? "install"
                              : action == AppAction.Upgrade ? "update" : "uninstall";
                string message = L.T("¿Seguro que quieres " + verbEs + " esto?\n\n",
                                     "Are you sure you want to " + verbEn + " this?\n\n")
                    + string.Join("\n", names.ToArray())
                    + (action == AppAction.Uninstall
                        ? L.T("\n\nSe desinstala con winget. Tus datos de la aplicación pueden quedarse o borrarse según el programa.",
                              "\n\nIt uninstalls via winget. Your app data may stay or be removed depending on the program.")
                        : L.T("\n\nwinget descarga desde la fuente oficial indicada en cada ID.",
                              "\n\nwinget downloads from the official source listed for each ID."));
                if (MessageBox.Show(this, message, "InstallNest",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
            }

            _busy = true;
            _cts = new CancellationTokenSource();
            UpdateSelectionBar();
            ShowPage(4);
            _progressTitle.Text = simulate
                ? L.T("Simulación: no se instala nada real", "Simulation: nothing real is installed")
                : action == AppAction.Install ? L.T("Instalando…", "Installing…")
                : action == AppAction.Upgrade ? L.T("Actualizando…", "Updating…")
                : L.T("Desinstalando…", "Uninstalling…");
            _cancelButton.Visibility = Visibility.Visible;
            _backButton.Visibility = Visibility.Collapsed;
            _logBox.Text = "";
            _progressHost.Children.Clear();
            var rowHosts = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
            foreach (CatalogApp a in apps)
            {
                a.Status = RowStatus.Pending;
                a.Detail = "";
                Border row = AppRow(a, false);
                rowHosts[a.Id] = row;
                _progressHost.Children.Add(row);
            }
            _progress.Visibility = Visibility.Visible;
            _progress.IsIndeterminate = false;
            _progress.Value = 0;

            CancellationToken token = _cts.Token;
            Task.Factory.StartNew(delegate
            {
                return WingetService.RunBatchAsync(apps, action, simulate,
                    delegate(int n, int total, CatalogApp app, string line)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            _progress.Value = total == 0 ? 100 : (n * 100.0 / total);
                            if (line != null)
                            {
                                _logBox.AppendText(line + "\n");
                                _logBox.ScrollToEnd();
                            }
                            else
                            {
                                Border old;
                                if (rowHosts.TryGetValue(app.Id, out old))
                                {
                                    int index = _progressHost.Children.IndexOf(old);
                                    Border fresh = AppRow(app, false);
                                    _progressHost.Children.RemoveAt(index);
                                    _progressHost.Children.Insert(index, fresh);
                                    rowHosts[app.Id] = fresh;
                                }
                                SetStatus(delegate
                                {
                                    return "(" + n + "/" + total + ") " + app.Name + " — " + app.StateText;
                                });
                            }
                        }));
                    }, token).Result;
            }).ContinueWith(delegate(Task<BatchSummary> task)
            {
                _busy = false;
                _progress.Visibility = Visibility.Collapsed;
                _cancelButton.Visibility = Visibility.Collapsed;
                _backButton.Visibility = Visibility.Visible;
                if (task.IsCanceled || (task.IsFaulted && task.Exception != null
                    && task.Exception.GetBaseException() is OperationCanceledException))
                {
                    _progressTitle.Text = L.T("Detenido por ti.", "Stopped by you.");
                    SetStatus(delegate { return L.T("Proceso detenido. Lo ya hecho, hecho queda.", "Process stopped. What was done stays done."); });
                }
                else if (task.IsFaulted || task.Result == null)
                {
                    _progressTitle.Text = L.T("Algo falló en el proceso.", "Something failed during the process.");
                    SetStatus(delegate { return L.T("Revisa el registro de la derecha.", "Check the log on the right."); });
                }
                else
                {
                    BatchSummary s = task.Result;
                    _progressTitle.Text = simulate
                        ? L.T("Simulación terminada: se harían ", "Simulation done: would run ") + s.Simulated
                          + L.T(" operaciones, sin tocar nada.", " operations, touching nothing.")
                        : L.T("Terminado: ", "Done: ") + s.Done + L.T(" bien, ", " ok, ")
                          + s.Already + L.T(" ya estaban, ", " already there, ")
                          + s.Failed + L.T(" para revisar.", " to review.");
                    SetStatus(delegate { return _progressTitle.Text; });
                    if (s.Review.Count > 0)
                        _logBox.AppendText("\n" + L.T("Para revisar: ", "To review: ")
                            + string.Join(", ", s.Review.ToArray()) + "\n");
                }
                RefreshSummaries();
                RefreshAllRows();
                UpdateSelectionBar();
                if (!simulate && !Program.Simulate) LoadInstalledAsync();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
