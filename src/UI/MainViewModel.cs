using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EImzaOtoKurulum
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly Dispatcher _dispatcher;
        private readonly string _baseDir;
        private readonly DispatcherTimer _elapsedTimer;
        private DateTime _runStartTime;
        private CancellationTokenSource _cts;
        private SystemSnapshot _snapshot;
        private string _lastLogFilePath;
        private InstallStepItem _cleanSystemStep;
        private InstallStepItem _optionalJava32Step;
        private bool _lastRunWasUninstallOnly;

        private static readonly Geometry ChevronDown = FreezeGeo("M 0,0 L 4.5,4.5 L 9,0");
        private static readonly Geometry ChevronUp = FreezeGeo("M 0,4.5 L 4.5,0 L 9,4.5");

        public Action OnAdvancedExpandedAction { get; set; }

        public ObservableCollection<InstallStepItem> AllSteps { get; private set; }
        public ObservableCollection<InstallStepItem> VisibleSteps { get; private set; }
        public ImageSource BrandLogoSource { get; private set; }

        public RelayCommand ToggleAdvancedCommand { get; private set; }
        public RelayCommand RescanCommand { get; private set; }
        public RelayCommand PrimaryActionCommand { get; private set; }
        public RelayCommand UninstallOnlyCommand { get; private set; }
        public RelayCommand OpenLogFileCommand { get; private set; }
        public RelayCommand LaunchAkiaCommand { get; private set; }
        public RelayCommand RebootSystemCommand { get; private set; }
        public RelayCommand BackToListCommand { get; private set; }

        private bool _isRunning;
        public bool IsRunning
        {
            get { return _isRunning; }
            set
            {
                if (_isRunning != value)
                {
                    _isRunning = value;
                    if (value && _isAdvancedOpen)
                    {
                        IsAdvancedOpen = false;
                    }
                    foreach (var s in AllSteps)
                    {
                        s.IsEnabledForToggle = !value && s.IsPackageAvailable;
                    }
                    NotifyLayoutStateChanged();
                }
            }
        }

        public bool IsIdle { get { return !_isRunning; } }

        private bool _showCompletionScreen;
        public bool ShowCompletionScreen
        {
            get { return _showCompletionScreen; }
            set
            {
                if (_showCompletionScreen != value)
                {
                    _showCompletionScreen = value;
                    NotifyLayoutStateChanged();
                }
            }
        }

        private bool _lastRunHadErrors;
        public bool LastRunHadErrors
        {
            get { return _lastRunHadErrors; }
            set
            {
                _lastRunHadErrors = value;
                OnPropertyChanged("CompletionIconBg");
                OnPropertyChanged("CompletionIconFg");
                OnPropertyChanged("CompletionIconGeometry");
                OnPropertyChanged("CompletionTitleText");
                OnPropertyChanged("CompletionSubtitleText");
            }
        }

        private bool _isAdvancedOpen;
        public bool IsAdvancedOpen
        {
            get { return _isAdvancedOpen; }
            set
            {
                if (_isAdvancedOpen != value)
                {
                    _isAdvancedOpen = value;
                    foreach (var s in AllSteps)
                    {
                        s.ShowCheckbox = value;
                    }
                    RefreshVisibleSteps();
                    OnPropertyChanged("IsAdvancedOpen");
                    OnPropertyChanged("AdvancedPanelVisibility");
                    OnPropertyChanged("AdvancedButtonText");
                    OnPropertyChanged("AdvancedChevronGeometry");
                    if (value && OnAdvancedExpandedAction != null)
                    {
                        _dispatcher.BeginInvoke(new Action(delegate { OnAdvancedExpandedAction(); }), DispatcherPriority.Background);
                    }
                }
            }
        }

        private bool _cleanInstallMode;
        public bool CleanInstallMode
        {
            get { return _cleanInstallMode; }
            set
            {
                if (_cleanInstallMode != value)
                {
                    _cleanInstallMode = value;
                    if (value && _skipAlreadyInstalled)
                    {
                        _skipAlreadyInstalled = false;
                        OnPropertyChanged("SkipAlreadyInstalled");
                    }
                    if (_cleanSystemStep != null)
                    {
                        _cleanSystemStep.IsSelected = value;
                    }
                    foreach (var s in AllSteps)
                    {
                        s.IsCleanInstallActive = value;
                    }
                    RefreshVisibleSteps();
                    OnPropertyChanged("CleanInstallMode");
                    OnPropertyChanged("CleanCardBg");
                    OnPropertyChanged("CleanCardBorder");
                    OnPropertyChanged("CleanIconBoxBg");
                    OnPropertyChanged("CleanIconBoxBorder");
                    OnPropertyChanged("CleanIconStroke");
                    OnPropertyChanged("StartButtonText");
                    OnPropertyChanged("FooterNoteText");
                }
            }
        }

        private bool _cleanOldJava8 = true;
        public bool CleanOldJava8
        {
            get { return _cleanOldJava8; }
            set
            {
                if (_cleanOldJava8 != value)
                {
                    _cleanOldJava8 = value;
                    OnPropertyChanged("CleanOldJava8");
                }
            }
        }

        public Visibility CleanCardVisibility
        {
            get { return (!_isRunning && !_showCompletionScreen) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Brush CleanCardBg
        {
            get { return _cleanInstallMode ? ThemePalette.BlueSoftBg : ThemePalette.PureWhite; }
        }

        public Brush CleanCardBorder
        {
            get { return _cleanInstallMode ? ThemePalette.BlueSoftBorder : ThemePalette.NeutralBorder; }
        }

        public Brush CleanIconBoxBg
        {
            get { return _cleanInstallMode ? ThemePalette.PureWhite : ThemePalette.NeutralSurfaceBg; }
        }

        public Brush CleanIconBoxBorder
        {
            get { return _cleanInstallMode ? ThemePalette.BlueSoftBorder : ThemePalette.NeutralBorder; }
        }

        public Brush CleanIconStroke
        {
            get { return _cleanInstallMode ? ThemePalette.CyanBrush : ThemePalette.InkSecondary; }
        }

        public string StartButtonText
        {
            get { return _cleanInstallMode ? "Temiz Kurulumu Başlat" : "Kurulumu Başlat"; }
        }

        private bool _include32BitJavaOn64Os;
        public bool Include32BitJavaOn64Os
        {
            get { return _include32BitJavaOn64Os; }
            set
            {
                if (_include32BitJavaOn64Os != value)
                {
                    _include32BitJavaOn64Os = value;
                    if (_optionalJava32Step != null && _optionalJava32Step.IsPackageAvailable)
                    {
                        _optionalJava32Step.IsSelected = value;
                    }
                    RefreshVisibleSteps();
                    OnPropertyChanged("Include32BitJavaOn64Os");
                }
            }
        }

        private bool _showInstallerWizards;
        public bool ShowInstallerWizards
        {
            get { return _showInstallerWizards; }
            set
            {
                _showInstallerWizards = value;
                OnPropertyChanged("ShowInstallerWizards");
            }
        }

        private bool _skipAlreadyInstalled;
        public bool SkipAlreadyInstalled
        {
            get { return _skipAlreadyInstalled; }
            set
            {
                _skipAlreadyInstalled = value;
                OnPropertyChanged("SkipAlreadyInstalled");
            }
        }

        private int _progressPercent;
        public int ProgressPercent
        {
            get { return _progressPercent; }
            set
            {
                _progressPercent = value;
                OnPropertyChanged("ProgressPercent");
                OnPropertyChanged("ProgressMetaText");
            }
        }

        private string _elapsedShort = "00:00";
        public string ProgressMetaText
        {
            get { return string.Format("%{0}   •   {1}", _progressPercent, _elapsedShort); }
        }

        private string _currentStepText = "Hazırlanıyor...";
        public string CurrentStepText
        {
            get { return _currentStepText; }
            set
            {
                _currentStepText = value;
                OnPropertyChanged("CurrentStepText");
            }
        }

        // Top Titlebar Tag
        public string SystemTagText
        {
            get
            {
                string os = (_snapshot != null && !string.IsNullOrEmpty(_snapshot.OsCaption)) ? _snapshot.OsCaption : "Windows";
                string arch = Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit";
                return string.Format("{0}  •  {1}", os, arch);
            }
        }

        // Dynamic Hero Copy
        public string HeadlineText
        {
            get
            {
                if (_isRunning)
                    return _lastRunWasUninstallOnly ? "Eski sistem kaldırılıyor..." : (_cleanInstallMode ? "Temiz kurulum yapılıyor..." : "Bileşenler kuruluyor...");
                return "E-İmzanızı kullanıma hazırlayın";
            }
        }

        public string FooterNoteText
        {
            get
            {
                if (_isRunning)
                    return "Pencereyi kapatmayın, işlem birazdan tamamlanacak.";
                return _cleanInstallMode ? "Temizlik + kurulum yaklaşık 2–3 dk sürer" : "Yaklaşık 1–2 dakika sürer";
            }
        }

        public string SubtitleText
        {
            get
            {
                return _isRunning
                    ? "Lütfen işlem tamamlanana kadar bekleyin. Tüm kurulum adımları arka planda otomatik olarak gerçekleştiriliyor."
                    : "Bilgisayarınız için gerekli tüm akıllı kart sürücüleri ve imzalama yazılımları uygun sırayla kurulacaktır.";
            }
        }

        // Visibilities
        public Visibility SetupViewVisibility
        {
            get { return _showCompletionScreen ? Visibility.Collapsed : Visibility.Visible; }
        }

        public Visibility CompletionViewVisibility
        {
            get { return _showCompletionScreen ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility InstallingBarVisibility
        {
            get { return _isRunning ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility UsbNoticeVisibility
        {
            get
            {
                return (!_isRunning && !_showCompletionScreen && _snapshot != null && _snapshot.HasSmartCardReaderPlugged)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }

        public Visibility AdvancedPanelVisibility
        {
            get { return (_isAdvancedOpen && !_isRunning && !_showCompletionScreen) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility AdvancedButtonVisibility
        {
            get { return (!_isRunning && !_showCompletionScreen) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public string AdvancedButtonText
        {
            get { return _isAdvancedOpen ? "Seçenekleri Gizle" : "Gelişmiş Seçenekler"; }
        }

        public Geometry AdvancedChevronGeometry
        {
            get { return _isAdvancedOpen ? ChevronUp : ChevronDown; }
        }

        public Visibility Legacy32JavaOptionVisibility
        {
            get
            {
                return (Environment.Is64BitOperatingSystem && _optionalJava32Step != null && _optionalJava32Step.IsPackageAvailable)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }

        public Visibility StartButtonVisibility
        {
            get { return (!_isRunning && !_showCompletionScreen) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility CancelButtonVisibility
        {
            get { return (_isRunning && !_showCompletionScreen) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility FooterNoteVisibility
        {
            get { return !_showCompletionScreen ? Visibility.Visible : Visibility.Collapsed; }
        }

        // Completion Screen Properties
        public Brush CompletionIconBg
        {
            get { return _lastRunHadErrors ? ThemePalette.AmberSoftBg : FreezeBrush(new SolidColorBrush(Color.FromRgb(220, 252, 231))); }
        }

        public Brush CompletionIconFg
        {
            get { return _lastRunHadErrors ? ThemePalette.AmberBrush : ThemePalette.EmeraldBrush; }
        }

        public Geometry CompletionIconGeometry
        {
            get { return _lastRunHadErrors ? VectorIcons.AlertMark : VectorIcons.CheckMark; }
        }

        public string CompletionTitleText
        {
            get
            {
                if (_lastRunWasUninstallOnly)
                    return _lastRunHadErrors ? "Eski sistem temizlendi (Raporu inceleyin)" : "Eski e-imza sistemi tamamen kaldırıldı";
                return _lastRunHadErrors ? "Kurulum tamamlandı (Bazı adımları kontrol edin)" : "E-İmza kurulumu tamamlandı";
            }
        }

        public string CompletionSubtitleText
        {
            get
            {
                if (_lastRunWasUninstallOnly)
                    return "Mevcut e-imza yazılımları, eski servisler ve sistem kalıntıları bilgisayarınızdan temizlendi. Tam temizliğin tamamlanması için yeniden başlatmanız önerilir.";
                return _lastRunHadErrors
                    ? "Bazı bileşenler kurulurken uyarı oluştu. Detaylar için kurulum raporunu inceleyebilir veya bilgisayarınızı yeniden başlatıp tekrar deneyebilirsiniz."
                    : "Gerekli tüm sürücü ve imzalama yazılımları bilgisayarınıza başarıyla yüklendi. E-imzanızı kullanmaya başlamak için iki kısa adım kaldı:";
            }
        }

        public Visibility OpenLogVisibility
        {
            get { return (!string.IsNullOrEmpty(_lastLogFilePath) && File.Exists(_lastLogFilePath)) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility LaunchAkiaVisibility
        {
            get { return (_snapshot != null && !string.IsNullOrEmpty(_snapshot.AkiaExePath) && File.Exists(_snapshot.AkiaExePath)) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public MainViewModel(Dispatcher dispatcher, string baseDir)
        {
            _dispatcher = dispatcher;
            _baseDir = baseDir;
            AllSteps = new ObservableCollection<InstallStepItem>();
            VisibleSteps = new ObservableCollection<InstallStepItem>();
            BrandLogoSource = LoadEmbeddedBrandLogo();

            _elapsedTimer = new DispatcherTimer();
            _elapsedTimer.Interval = TimeSpan.FromSeconds(1);
            _elapsedTimer.Tick += delegate
            {
                var span = DateTime.Now - _runStartTime;
                _elapsedShort = string.Format("{0:00}:{1:00}", (int)span.TotalMinutes, span.Seconds);
                OnPropertyChanged("ProgressMetaText");
            };

            ToggleAdvancedCommand = new RelayCommand(delegate { IsAdvancedOpen = !IsAdvancedOpen; });
            RescanCommand = new RelayCommand(delegate { PerformSystemScan(); });
            PrimaryActionCommand = new RelayCommand(delegate { OnPrimaryAction(); });
            UninstallOnlyCommand = new RelayCommand(delegate { OnUninstallOnlyAction(); });
            OpenLogFileCommand = new RelayCommand(delegate { OpenLogReport(); });
            LaunchAkiaCommand = new RelayCommand(delegate { LaunchAkiaTool(); });
            RebootSystemCommand = new RelayCommand(delegate { PromptAndReboot(); });
            BackToListCommand = new RelayCommand(delegate { ShowCompletionScreen = false; });

            BuildStepCatalog();
            PerformSystemScan();
            RefreshVisibleSteps();
        }

        private void BuildStepCatalog()
        {
            AllSteps.Clear();
            bool is64 = Environment.Is64BitOperatingSystem;

            _cleanSystemStep = new InstallStepItem
            {
                Kind = StepKind.CleanOldSystem,
                Order = 0,
                BaseIconGeometry = VectorIcons.CleanSweep,
                Title = "Eski E-İmza Kalıntılarını Temizle",
                Description = "Mevcut e-imza sürücüleri, eski servisler, sistem kütüphaneleri ve önbellekler kaldırılır",
                IsVirtualStep = true,
                Is64BitTarget = is64,
                IsSelected = false,
                SelectionChangedCallback = OnAnyStepSelectionChanged
            };
            AllSteps.Add(_cleanSystemStep);

            if (is64)
            {
                AllSteps.Add(CreateStep(
                    StepKind.Java64, 1, VectorIcons.JavaLayers,
                    "Java Çalışma Ortamı",
                    "E-imza ve tarayıcı bağlantılarının çalışması için gerekli temel altyapı",
                    "jre-8u513-windows-x64.exe", true, false, true));

                _optionalJava32Step = CreateStep(
                    StepKind.Java32, 2, VectorIcons.JavaLayers,
                    "Java Çalışma Ortamı (32-Bit Ek Uyumluluk)",
                    "UYAP ve eski 32-bit kurumsal masaüstü yazılımları için ek Java desteği",
                    "jre-8u513-windows-i586.exe", false, true, false);
                AllSteps.Add(_optionalJava32Step);

                AllSteps.Add(CreateStep(
                    StepKind.Akis, 3, VectorIcons.SmartCard,
                    "AKİS Akıllı Kart Sürücüsü",
                    "USB e-imza okuyucu tanıtımı, sertifika görüntüleme ve PIN yönetimi",
                    "E-imzatr_Akis_Windows_64_Bit.zip", true, false, true));

                AllSteps.Add(CreateStep(
                    StepKind.EsyaClient, 4, VectorIcons.ShieldCheck,
                    "ESYA İmzalama Servisi",
                    "e-Devlet ve kurumsal portallarda elektronik imza doğrulama bileşeni",
                    "E-imzatr_Esya_Client_Windows_64_Bit.zip", true, false, true));

                AllSteps.Add(CreateStep(
                    StepKind.Zamane, 5, VectorIcons.Clock,
                    "Zamane Zaman Damgası",
                    "İmzalanan belgelere resmi elektronik zaman damgası ekleme aracı",
                    "E-imzatr_Zamane_Windows-64-Bit.zip", true, false, true));
            }
            else
            {
                AllSteps.Add(CreateStep(
                    StepKind.Java32, 1, VectorIcons.JavaLayers,
                    "Java Çalışma Ortamı",
                    "E-imza ve tarayıcı bağlantılarının çalışması için gerekli temel altyapı",
                    "jre-8u513-windows-i586.exe", false, false, true));

                AllSteps.Add(CreateStep(
                    StepKind.Akis, 2, VectorIcons.SmartCard,
                    "AKİS Akıllı Kart Sürücüsü",
                    "USB e-imza okuyucu tanıtımı, sertifika görüntüleme ve PIN yönetimi",
                    "E-imzatr_Akis_Windows_32_Bit.zip", false, false, true));

                AllSteps.Add(CreateStep(
                    StepKind.EsyaClient, 3, VectorIcons.ShieldCheck,
                    "ESYA İmzalama Servisi",
                    "e-Devlet ve kurumsal portallarda elektronik imza doğrulama bileşeni",
                    "E-imzatr_Esya_Client_Windows_32_Bit.zip", false, false, true));

                AllSteps.Add(CreateStep(
                    StepKind.Zamane, 4, VectorIcons.Clock,
                    "Zamane Zaman Damgası",
                    "İmzalanan belgelere resmi elektronik zaman damgası ekleme aracı",
                    "E-imzatr_Zamane_Windows-32-Bit.zip", false, false, true));
            }

            AllSteps.Add(CreateStep(
                StepKind.SystemDlls, is64 ? 6 : 5, VectorIcons.SystemBox,
                "Sistem İmza Kütüphaneleri",
                "İmzalama programlarının ihtiyaç duyduğu yardımcı sistem dosyaları",
                "E-imzatr_Windows.zip", is64, false, true));

            var svcStep = new InstallStepItem
            {
                Kind = StepKind.SmartCardService,
                Order = is64 ? 7 : 6,
                BaseIconGeometry = VectorIcons.ServiceChip,
                Title = "Windows Akıllı Kart Servisi",
                Description = "E-imza kartınızın takıldığında otomatik algılanmasını sağlayan sistem servisi",
                IsVirtualStep = true,
                Is64BitTarget = is64,
                IsSelected = true
            };
            AllSteps.Add(svcStep);
        }

        private InstallStepItem CreateStep(
            StepKind kind,
            int order,
            Geometry iconGeo,
            string title,
            string desc,
            string fileName,
            bool is64Target,
            bool optional32On64,
            bool defaultSelected)
        {
            string resolved = SystemScanner.ResolvePackagePath(_baseDir, fileName);
            bool hasEmbedded = EmbeddedPackageStore.HasPackage(fileName);
            bool hasExternal = File.Exists(resolved);
            long size = hasEmbedded
                ? EmbeddedPackageStore.GetPackageSize(fileName)
                : (hasExternal ? new FileInfo(resolved).Length : 0);

            var item = new InstallStepItem
            {
                Kind = kind,
                Order = order,
                BaseIconGeometry = iconGeo,
                Title = title,
                Description = desc,
                PackageFileName = fileName,
                FullPackagePath = resolved,
                PackageSizeBytes = size,
                Is64BitTarget = is64Target,
                IsOptional32BitOn64OS = optional32On64,
                IsSelected = defaultSelected && (hasEmbedded || hasExternal),
                SelectionChangedCallback = OnAnyStepSelectionChanged
            };

            if (!item.IsPackageAvailable)
            {
                item.State = StepState.MissingPackage;
                item.IsEnabledForToggle = false;
            }

            return item;
        }

        private void OnAnyStepSelectionChanged()
        {
            if (_optionalJava32Step != null && _include32BitJavaOn64Os != _optionalJava32Step.IsSelected)
            {
                _include32BitJavaOn64Os = _optionalJava32Step.IsSelected;
                OnPropertyChanged("Include32BitJavaOn64Os");
            }
            if (_cleanSystemStep != null && _cleanInstallMode != _cleanSystemStep.IsSelected)
            {
                CleanInstallMode = _cleanSystemStep.IsSelected;
            }
        }

        private void RefreshVisibleSteps()
        {
            VisibleSteps.Clear();
            foreach (var s in AllSteps)
            {
                // Show Step 0 (CleanOldSystem) only when CleanInstallMode is enabled
                if (s.Kind == StepKind.CleanOldSystem && !s.IsSelected)
                    continue;
                // Hide unchecked or unavailable optional 32-bit Java from checklist
                if (s.IsOptional32BitOn64OS && (!s.IsPackageAvailable || (!s.IsSelected && !_isAdvancedOpen)))
                    continue;
                VisibleSteps.Add(s);
            }

            for (int i = 0; i < VisibleSteps.Count; i++)
            {
                VisibleSteps[i].IsLastRow = (i == VisibleSteps.Count - 1);
            }
        }

        public void PerformSystemScan()
        {
            _snapshot = SystemScanner.ScanSystem();

            foreach (var step in AllSteps)
            {
                if (!step.IsVirtualStep)
                {
                    step.FullPackagePath = SystemScanner.ResolvePackagePath(_baseDir, step.PackageFileName);
                    bool hasEmbedded = EmbeddedPackageStore.HasPackage(step.PackageFileName);
                    bool hasExternal = File.Exists(step.FullPackagePath);
                    if (hasEmbedded || hasExternal)
                    {
                        step.PackageSizeBytes = hasEmbedded
                            ? EmbeddedPackageStore.GetPackageSize(step.PackageFileName)
                            : new FileInfo(step.FullPackagePath).Length;
                        if (step.State == StepState.MissingPackage) step.State = StepState.Ready;
                        if (!_isRunning) step.IsEnabledForToggle = true;
                    }
                    else
                    {
                        step.State = StepState.MissingPackage;
                        step.IsSelected = false;
                        step.IsEnabledForToggle = false;
                    }
                    step.RefreshPackageBindings();
                }

                switch (step.Kind)
                {
                    case StepKind.Java64:
                        step.IsCurrentlyInstalled = !string.IsNullOrEmpty(_snapshot.Java64Version);
                        step.InstalledVersionInfo = _snapshot.Java64Version ?? "";
                        break;
                    case StepKind.Java32:
                        step.IsCurrentlyInstalled = !string.IsNullOrEmpty(_snapshot.Java32Version);
                        step.InstalledVersionInfo = _snapshot.Java32Version ?? "";
                        break;
                    case StepKind.Akis:
                        step.IsCurrentlyInstalled = !string.IsNullOrEmpty(_snapshot.AkisVersion);
                        step.InstalledVersionInfo = _snapshot.AkisVersion ?? "";
                        break;
                    case StepKind.EsyaClient:
                        step.IsCurrentlyInstalled = !string.IsNullOrEmpty(_snapshot.EsyaVersion);
                        step.InstalledVersionInfo = _snapshot.EsyaVersion ?? "";
                        break;
                    case StepKind.Zamane:
                        step.IsCurrentlyInstalled = !string.IsNullOrEmpty(_snapshot.ZamaneVersion);
                        step.InstalledVersionInfo = _snapshot.ZamaneVersion ?? "";
                        break;
                    case StepKind.SystemDlls:
                        step.IsCurrentlyInstalled = _snapshot.InstalledDllCount >= _snapshot.ExpectedDllCount;
                        step.InstalledVersionInfo = string.Format("{0}/{1}", _snapshot.InstalledDllCount, _snapshot.ExpectedDllCount);
                        break;
                    case StepKind.SmartCardService:
                        step.IsCurrentlyInstalled = _snapshot.IsSmartCardServiceRunning;
                        step.InstalledVersionInfo = _snapshot.SmartCardServiceStatus;
                        break;
                }

                if (!_isRunning && step.IsPackageAvailable && step.State != StepState.Completed)
                {
                    step.CustomStatusNote = null;
                    step.State = StepState.Ready;
                }
            }

            OnPropertyChanged("SystemTagText");
            OnPropertyChanged("UsbNoticeVisibility");
            OnPropertyChanged("LaunchAkiaVisibility");
            OnPropertyChanged("Legacy32JavaOptionVisibility");
        }

        private async void OnPrimaryAction()
        {
            if (_isRunning)
            {
                if (_cts != null && !_cts.IsCancellationRequested)
                {
                    _cts.Cancel();
                    CurrentStepText = "Durduruluyor, mevcut işlemin tamamlanması bekleniyor...";
                }
                return;
            }

            var selected = new List<InstallStepItem>();
            foreach (var s in AllSteps)
            {
                if (s.IsSelected) selected.Add(s);
            }

            if (selected.Count == 0)
            {
                MessageBox.Show("Devam etmek için en az bir kurulum bileşeni seçili olmalıdır.", "Bileşen Seçilmedi", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _lastRunWasUninstallOnly = (selected.Count == 1 && selected[0].Kind == StepKind.CleanOldSystem);
            await RunSelectedPipelineAsync(selected, _cleanInstallMode || _lastRunWasUninstallOnly);
        }

        private async void OnUninstallOnlyAction()
        {
            if (_isRunning || _cleanSystemStep == null) return;

            var confirm = MessageBox.Show(
                "Bilgisayarınızdaki mevcut e-imza yazılımları (AKİS, ESYA, Zamane), eski sistem kütüphaneleri ve e-imza önbellekleri tamamen kaldırılacak.\n\n" +
                (CleanOldJava8 ? "Seçiminize göre mevcut Java 8 sürümü de kaldırılacaktır (JDK geliştirici paketlerine dokunulmaz).\n\n" : "") +
                "Yeni kurulum yapılmadan yalnızca kaldırma işlemi başlatılsın mı?",
                "Eski E-İmza Sistemini Tamamen Kaldır",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            _lastRunWasUninstallOnly = true;
            _cleanSystemStep.IsSelected = true;
            VisibleSteps.Clear();
            _cleanSystemStep.IsLastRow = true;
            VisibleSteps.Add(_cleanSystemStep);

            var onlyCleanList = new List<InstallStepItem> { _cleanSystemStep };
            await RunSelectedPipelineAsync(onlyCleanList, true);

            if (!_cleanInstallMode)
            {
                _cleanSystemStep.IsSelected = false;
            }
            RefreshVisibleSteps();
        }

        private async System.Threading.Tasks.Task RunSelectedPipelineAsync(List<InstallStepItem> selected, bool isCleanRun)
        {
            PerformSystemScan();

            foreach (var s in AllSteps)
            {
                s.CustomStatusNote = null;
                if (selected.Contains(s))
                    s.State = StepState.Pending;
                else if (s.IsPackageAvailable)
                    s.State = StepState.Ready;
            }

            if (!_lastRunWasUninstallOnly)
            {
                RefreshVisibleSteps();
            }

            ProgressPercent = 0;
            _elapsedShort = "00:00";
            _runStartTime = DateTime.Now;
            _elapsedTimer.Start();
            _cts = new CancellationTokenSource();
            ShowCompletionScreen = false;
            IsRunning = true;

            var engine = new InstallerEngine(
                null,
                delegate(int pct, string stepLabel)
                {
                    _dispatcher.BeginInvoke(new Action(delegate
                    {
                        ProgressPercent = pct;
                        CurrentStepText = stepLabel;
                    }));
                });

            var runOptions = new InstallRunOptions
            {
                SilentMode = !this.ShowInstallerWizards,
                SkipAlreadyInstalled = this.SkipAlreadyInstalled,
                CleanInstallMode = isCleanRun,
                CleanOldJava8 = this.CleanOldJava8,
                BaseDirectory = _baseDir,
                SoftEjectDeviceIds = (_snapshot != null && _snapshot.HasSmartCardReaderPlugged)
                    ? _snapshot.SmartCardDeviceIds
                    : null
            };

            InstallRunResult res = await engine.ExecutePipelineAsync(selected, runOptions, _cts.Token);

            _elapsedTimer.Stop();
            _lastLogFilePath = res.LogFilePath;
            OnPropertyChanged("OpenLogVisibility");

            IsRunning = false;
            PerformSystemScan();

            foreach (var s in selected)
            {
                if (!res.Cancelled && s.State == StepState.Ready)
                {
                    s.State = StepState.Completed;
                }
            }

            if (!res.Cancelled)
            {
                OnPropertyChanged("CompletionTitleText");
                OnPropertyChanged("CompletionSubtitleText");
                LastRunHadErrors = res.FailedSteps > 0;
                ShowCompletionScreen = true;
            }
        }

        private void NotifyLayoutStateChanged()
        {
            OnPropertyChanged("IsRunning");
            OnPropertyChanged("IsIdle");
            OnPropertyChanged("HeadlineText");
            OnPropertyChanged("SubtitleText");
            OnPropertyChanged("SetupViewVisibility");
            OnPropertyChanged("CompletionViewVisibility");
            OnPropertyChanged("CleanCardVisibility");
            OnPropertyChanged("InstallingBarVisibility");
            OnPropertyChanged("UsbNoticeVisibility");
            OnPropertyChanged("AdvancedPanelVisibility");
            OnPropertyChanged("AdvancedButtonVisibility");
            OnPropertyChanged("StartButtonVisibility");
            OnPropertyChanged("CancelButtonVisibility");
            OnPropertyChanged("FooterNoteVisibility");
            OnPropertyChanged("FooterNoteText");
        }

        private void OpenLogReport()
        {
            try
            {
                if (!string.IsNullOrEmpty(_lastLogFilePath) && File.Exists(_lastLogFilePath))
                {
                    Process.Start(new ProcessStartInfo(_lastLogFilePath) { UseShellExecute = true });
                }
            }
            catch { }
        }

        private void LaunchAkiaTool()
        {
            try
            {
                if (_snapshot != null && !string.IsNullOrEmpty(_snapshot.AkiaExePath) && File.Exists(_snapshot.AkiaExePath))
                {
                    Process.Start(new ProcessStartInfo(_snapshot.AkiaExePath) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Kart İzleme Aracı başlatılamadı:\n" + ex.Message, "Bilgi", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void PromptAndReboot()
        {
            var res = MessageBox.Show(
                "Açık olan belgelerinizi kaydettiğinizden emin olun.\n\nBilgisayarınız şimdi yeniden başlatılsın mı?",
                "Yeniden Başlat",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 3 /c \"E-Imza kurulumu tamamlandi. Bilgisayar yeniden baslatiliyor.\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    Application.Current.Shutdown();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Yeniden başlatma başlatılamadı: " + ex.Message);
                }
            }
        }

        private static ImageSource LoadEmbeddedBrandLogo()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("app.png"))
                {
                    if (s == null) return null;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = s;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private static Geometry FreezeGeo(string data)
        {
            var g = Geometry.Parse(data);
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        private static Brush FreezeBrush(Brush b)
        {
            if (b.CanFreeze) b.Freeze();
            return b;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }
}
