using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace EImzaOtoKurulum
{
    public enum StepKind
    {
        CleanOldSystem,
        Java64,
        Java32,
        Akis,
        EsyaClient,
        Zamane,
        SystemDlls,
        SmartCardService
    }

    public enum StepState
    {
        Ready,
        MissingPackage,
        Pending,
        Running,
        Completed,
        SkippedExisting,
        Warning,
        Failed
    }

    public static class VectorIcons
    {
        public static readonly Geometry JavaLayers = Parse("M12,3 L21,7.5 L12,12 L3,7.5 Z M3,12.5 L12,17 L21,12.5 M3,17 L12,21.5 L21,17");
        public static readonly Geometry SmartCard = Parse("M3,7 C3,5.9 3.9,5 5,5 L19,5 C20.1,5 21,5.9 21,7 L21,17 C21,18.1 20.1,19 19,19 L5,19 C3.9,19 3,18.1 3,17 Z M3,9.5 L21,9.5 M7,14.5 L11,14.5");
        public static readonly Geometry ShieldCheck = Parse("M12,3 L19,6 L19,11.8 C19,16.2 16,19.6 12,21 C8,19.6 5,16.2 5,11.8 L5,6 Z M9,12.2 L11.2,14.4 L15.5,9.8");
        public static readonly Geometry Clock = Parse("M12,3.5 A8.5,8.5 0 1,1 11.99,3.5 Z M12,7.5 L12,12.2 L15.2,14.2");
        public static readonly Geometry SystemBox = Parse("M4,6 C4,4.9 4.9,4 6,4 L18,4 C19.1,4 20,4.9 20,6 L20,18 C20,19.1 19.1,20 18,20 L6,20 C4.9,20 4,19.1 4,18 Z M9,4 L9,20 M9,12 L20,12");
        public static readonly Geometry ServiceChip = Parse("M7,7 L17,7 L17,17 L7,17 Z M9,3.5 L9,7 M15,3.5 L15,7 M9,17 L9,20.5 M15,17 L15,20.5 M3.5,9 L7,9 M3.5,15 L7,15 M17,9 L20.5,9 M17,15 L20.5,15");
        public static readonly Geometry CleanSweep = Parse("M4,6.5 L20,6.5 M9.5,3.5 L14.5,3.5 M6.5,6.5 L7.4,18.6 C7.5,19.7 8.4,20.5 9.5,20.5 L14.5,20.5 C15.6,20.5 16.5,19.7 16.6,18.6 L17.5,6.5 M10,10.8 L10,16.5 M14,10.8 L14,16.5");
        public static readonly Geometry CheckMark = Parse("M5,12.5 L9.8,17.2 L19,7.5");
        public static readonly Geometry AlertMark = Parse("M12,8 L12,13 M12,16.5 L12.02,16.5 M12,3.5 A8.5,8.5 0 1,1 11.99,3.5 Z");

        private static Geometry Parse(string data)
        {
            var g = Geometry.Parse(data);
            if (g.CanFreeze) g.Freeze();
            return g;
        }
    }

    public static class ThemePalette
    {
        // Clean institutional light-mode palette (mapped cleanly for both UI and Engine logs)
        public static readonly Brush InkPrimary = Freeze(new SolidColorBrush(Color.FromRgb(15, 23, 42)));      // #0F172A
        public static readonly Brush InkSecondary = Freeze(new SolidColorBrush(Color.FromRgb(71, 85, 105)));   // #475569
        public static readonly Brush InkMuted = Freeze(new SolidColorBrush(Color.FromRgb(100, 116, 139)));     // #64748B

        public static readonly Brush CyanBrush = Freeze(new SolidColorBrush(Color.FromRgb(200, 16, 46)));      // #C8102E Institutional E-İmza Crimson
        public static readonly Brush BlueBrush = Freeze(new SolidColorBrush(Color.FromRgb(190, 18, 60)));      // #BE123C
        public static readonly Brush EmeraldBrush = Freeze(new SolidColorBrush(Color.FromRgb(21, 128, 61)));   // #15803D Natural Green
        public static readonly Brush AmberBrush = Freeze(new SolidColorBrush(Color.FromRgb(180, 83, 9)));      // #B45309 Warm Amber
        public static readonly Brush RoseBrush = Freeze(new SolidColorBrush(Color.FromRgb(185, 28, 28)));      // #B91C1C Crisp Red
        public static readonly Brush SlateMutedBrush = InkMuted;
        public static readonly Brush SlateTextBrush = InkSecondary;

        // Subtle pill & icon surfaces
        public static readonly Brush NeutralSurfaceBg = Freeze(new SolidColorBrush(Color.FromRgb(248, 250, 252))); // #F8FAFC
        public static readonly Brush NeutralPillBg = Freeze(new SolidColorBrush(Color.FromRgb(243, 244, 246)));    // #F3F4F6
        public static readonly Brush NeutralBorder = Freeze(new SolidColorBrush(Color.FromRgb(226, 232, 240)));    // #E2E8F0

        public static readonly Brush BlueSoftBg = Freeze(new SolidColorBrush(Color.FromRgb(255, 241, 242)));       // #FFF1F2 Soft Crimson Tint
        public static readonly Brush BlueSoftBorder = Freeze(new SolidColorBrush(Color.FromRgb(254, 205, 211)));   // #FECDD3

        public static readonly Brush GreenSoftBg = Freeze(new SolidColorBrush(Color.FromRgb(240, 253, 244)));      // #F0FDF4
        public static readonly Brush GreenSoftBorder = Freeze(new SolidColorBrush(Color.FromRgb(187, 247, 208)));  // #BBF7D0

        public static readonly Brush AmberSoftBg = Freeze(new SolidColorBrush(Color.FromRgb(255, 251, 235)));      // #FFFBEB
        public static readonly Brush AmberSoftBorder = Freeze(new SolidColorBrush(Color.FromRgb(253, 230, 138)));  // #FDE68A

        public static readonly Brush RedSoftBg = Freeze(new SolidColorBrush(Color.FromRgb(254, 242, 242)));        // #FEF2F2
        public static readonly Brush RedSoftBorder = Freeze(new SolidColorBrush(Color.FromRgb(254, 202, 202)));    // #FECACA

        public static readonly Brush PureWhite = Freeze(new SolidColorBrush(Colors.White));
        public static readonly Brush RowDivider = Freeze(new SolidColorBrush(Color.FromRgb(241, 245, 249)));

        private static Brush Freeze(Brush b)
        {
            if (b.CanFreeze) b.Freeze();
            return b;
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly Action<object> _execute;
        private readonly Func<object, bool> _canExecute;

        public RelayCommand(Action<object> execute, Func<object, bool> canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object parameter)
        {
            return _canExecute == null || _canExecute(parameter);
        }

        public void Execute(object parameter)
        {
            _execute(parameter);
        }

        public event EventHandler CanExecuteChanged;

        public void RaiseCanExecuteChanged()
        {
            var handler = CanExecuteChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }

    public class LogEntryItem
    {
        public string Timestamp { get; set; }
        public string Message { get; set; }
        public Brush TextBrush { get; set; }
        public string FormattedLine
        {
            get { return string.Format("{0}  {1}", Timestamp, Message); }
        }
    }

    public class InstallStepItem : INotifyPropertyChanged
    {
        public StepKind Kind { get; set; }
        public int Order { get; set; }
        public Geometry BaseIconGeometry { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string PackageFileName { get; set; }
        public string FullPackagePath { get; set; }
        public long PackageSizeBytes { get; set; }
        public bool IsVirtualStep { get; set; }
        public bool Is64BitTarget { get; set; }
        public bool IsOptional32BitOn64OS { get; set; }

        private bool _isCleanInstallActive;
        public bool IsCleanInstallActive
        {
            get { return _isCleanInstallActive; }
            set
            {
                if (_isCleanInstallActive != value)
                {
                    _isCleanInstallActive = value;
                    OnPropertyChanged("IsCleanInstallActive");
                    OnPropertyChanged("StatusText");
                    OnPropertyChanged("StatusFg");
                    OnPropertyChanged("StatusBg");
                    OnPropertyChanged("StatusBorder");
                }
            }
        }

        private bool _showCheckbox;
        public bool ShowCheckbox
        {
            get { return _showCheckbox; }
            set
            {
                if (_showCheckbox != value)
                {
                    _showCheckbox = value;
                    OnPropertyChanged("ShowCheckbox");
                    OnPropertyChanged("CheckboxVisibility");
                }
            }
        }

        public Visibility CheckboxVisibility
        {
            get { return _showCheckbox ? Visibility.Visible : Visibility.Collapsed; }
        }

        private bool _isLastRow;
        public bool IsLastRow
        {
            get { return _isLastRow; }
            set
            {
                _isLastRow = value;
                OnPropertyChanged("RowBorderThickness");
            }
        }

        public Thickness RowBorderThickness
        {
            get { return _isLastRow ? new Thickness(0) : new Thickness(0, 0, 0, 1); }
        }

        private bool _isSelected;
        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged("IsSelected");
                    OnPropertyChanged("RowOpacity");
                    OnPropertyChanged("StatusText");
                    OnPropertyChanged("StatusFg");
                    OnPropertyChanged("StatusBg");
                    OnPropertyChanged("StatusBorder");
                    if (SelectionChangedCallback != null) SelectionChangedCallback();
                }
            }
        }

        private bool _isEnabledForToggle = true;
        public bool IsEnabledForToggle
        {
            get { return _isEnabledForToggle; }
            set
            {
                if (_isEnabledForToggle != value)
                {
                    _isEnabledForToggle = value;
                    OnPropertyChanged("IsEnabledForToggle");
                }
            }
        }

        private bool _isCurrentlyInstalled;
        public bool IsCurrentlyInstalled
        {
            get { return _isCurrentlyInstalled; }
            set
            {
                _isCurrentlyInstalled = value;
                OnPropertyChanged("IsCurrentlyInstalled");
                OnPropertyChanged("StatusText");
                OnPropertyChanged("StatusFg");
                OnPropertyChanged("StatusBg");
                OnPropertyChanged("StatusBorder");
            }
        }

        private string _installedVersionInfo = "";
        public string InstalledVersionInfo
        {
            get { return _installedVersionInfo; }
            set
            {
                _installedVersionInfo = value;
                OnPropertyChanged("InstalledVersionInfo");
            }
        }

        private StepState _state = StepState.Ready;
        public StepState State
        {
            get { return _state; }
            set
            {
                _state = value;
                OnPropertyChanged("State");
                OnPropertyChanged("DisplayIconGeometry");
                OnPropertyChanged("IconBoxBg");
                OnPropertyChanged("IconBoxBorder");
                OnPropertyChanged("IconStrokeBrush");
                OnPropertyChanged("StatusText");
                OnPropertyChanged("StatusFg");
                OnPropertyChanged("StatusBg");
                OnPropertyChanged("StatusBorder");
                OnPropertyChanged("RowBg");
            }
        }

        private string _customStatusNote;
        public string CustomStatusNote
        {
            get { return _customStatusNote; }
            set
            {
                _customStatusNote = value;
                OnPropertyChanged("CustomStatusNote");
                OnPropertyChanged("StatusText");
            }
        }

        public Action SelectionChangedCallback { get; set; }

        public bool IsPackageAvailable
        {
            get
            {
                return IsVirtualStep ||
                       EmbeddedPackageStore.HasPackage(PackageFileName) ||
                       (!string.IsNullOrEmpty(FullPackagePath) && File.Exists(FullPackagePath));
            }
        }

        public double RowOpacity
        {
            get { return (!IsPackageAvailable) ? 0.5 : (IsSelected ? 1.0 : 0.58); }
        }

        public Brush RowBg
        {
            get { return State == StepState.Running ? ThemePalette.BlueSoftBg : ThemePalette.PureWhite; }
        }

        public Geometry DisplayIconGeometry
        {
            get
            {
                if (State == StepState.Completed) return VectorIcons.CheckMark;
                if (State == StepState.Failed || State == StepState.MissingPackage) return VectorIcons.AlertMark;
                return BaseIconGeometry;
            }
        }

        public Brush IconBoxBg
        {
            get
            {
                switch (State)
                {
                    case StepState.Running: return ThemePalette.PureWhite;
                    case StepState.Completed: return ThemePalette.GreenSoftBg;
                    case StepState.Failed:
                    case StepState.MissingPackage: return ThemePalette.RedSoftBg;
                    default: return ThemePalette.NeutralSurfaceBg;
                }
            }
        }

        public Brush IconBoxBorder
        {
            get
            {
                switch (State)
                {
                    case StepState.Running: return ThemePalette.BlueSoftBorder;
                    case StepState.Completed: return ThemePalette.GreenSoftBorder;
                    case StepState.Failed:
                    case StepState.MissingPackage: return ThemePalette.RedSoftBorder;
                    default: return ThemePalette.NeutralBorder;
                }
            }
        }

        public Brush IconStrokeBrush
        {
            get
            {
                switch (State)
                {
                    case StepState.Running: return ThemePalette.CyanBrush;
                    case StepState.Completed: return ThemePalette.EmeraldBrush;
                    case StepState.Failed:
                    case StepState.MissingPackage: return ThemePalette.RoseBrush;
                    default: return ThemePalette.InkSecondary;
                }
            }
        }

        public string StatusText
        {
            get
            {
                if (!string.IsNullOrEmpty(CustomStatusNote)) return CustomStatusNote;
                if (!IsSelected && State == StepState.Ready) return "Seçilmedi";

                if (Kind == StepKind.CleanOldSystem)
                {
                    switch (State)
                    {
                        case StepState.Pending: return "Sırada";
                        case StepState.Running: return "Temizleniyor...";
                        case StepState.Completed:
                        case StepState.Warning: return "Temizlendi";
                        case StepState.Failed: return "Hata";
                        default: return "Temizlenecek";
                    }
                }

                switch (State)
                {
                    case StepState.MissingPackage: return "Dosya Eksik";
                    case StepState.Pending: return "Sırada";
                    case StepState.Running: return "Kuruluyor...";
                    case StepState.Completed: return "Tamamlandı";
                    case StepState.SkippedExisting: return "Atlandı (Kurulu)";
                    case StepState.Warning: return "Tamamlandı";
                    case StepState.Failed: return "Kurulamadı";
                    default:
                        if (_isCleanInstallActive && IsCurrentlyInstalled && Kind != StepKind.SmartCardService)
                            return "Sıfırdan Kurulacak";
                        return IsCurrentlyInstalled ? "Kurulu" : "Hazır";
                }
            }
        }

        public Brush StatusFg
        {
            get
            {
                if (!IsSelected && State == StepState.Ready) return ThemePalette.InkMuted;
                if (Kind == StepKind.CleanOldSystem && State == StepState.Ready) return ThemePalette.CyanBrush;
                switch (State)
                {
                    case StepState.MissingPackage:
                    case StepState.Failed:
                        return ThemePalette.RoseBrush;
                    case StepState.Running:
                        return ThemePalette.CyanBrush;
                    case StepState.Completed:
                        return ThemePalette.EmeraldBrush;
                    case StepState.SkippedExisting:
                    case StepState.Warning:
                        return ThemePalette.AmberBrush;
                    case StepState.Pending:
                        return ThemePalette.InkMuted;
                    default:
                        if (_isCleanInstallActive && IsCurrentlyInstalled && Kind != StepKind.SmartCardService)
                            return ThemePalette.InkSecondary;
                        return IsCurrentlyInstalled ? ThemePalette.EmeraldBrush : ThemePalette.InkSecondary;
                }
            }
        }

        public Brush StatusBg
        {
            get
            {
                if (!IsSelected && State == StepState.Ready) return ThemePalette.NeutralSurfaceBg;
                if (Kind == StepKind.CleanOldSystem && State == StepState.Ready) return ThemePalette.BlueSoftBg;
                switch (State)
                {
                    case StepState.MissingPackage:
                    case StepState.Failed:
                        return ThemePalette.RedSoftBg;
                    case StepState.Running:
                        return ThemePalette.PureWhite;
                    case StepState.Completed:
                        return ThemePalette.GreenSoftBg;
                    case StepState.SkippedExisting:
                    case StepState.Warning:
                        return ThemePalette.AmberSoftBg;
                    case StepState.Pending:
                        return ThemePalette.NeutralSurfaceBg;
                    default:
                        if (_isCleanInstallActive && IsCurrentlyInstalled && Kind != StepKind.SmartCardService)
                            return ThemePalette.NeutralPillBg;
                        return IsCurrentlyInstalled ? ThemePalette.GreenSoftBg : ThemePalette.NeutralPillBg;
                }
            }
        }

        public Brush StatusBorder
        {
            get
            {
                if (!IsSelected && State == StepState.Ready) return ThemePalette.NeutralBorder;
                if (Kind == StepKind.CleanOldSystem && State == StepState.Ready) return ThemePalette.BlueSoftBorder;
                switch (State)
                {
                    case StepState.MissingPackage:
                    case StepState.Failed:
                        return ThemePalette.RedSoftBorder;
                    case StepState.Running:
                        return ThemePalette.BlueSoftBorder;
                    case StepState.Completed:
                        return ThemePalette.GreenSoftBorder;
                    case StepState.SkippedExisting:
                    case StepState.Warning:
                        return ThemePalette.AmberSoftBorder;
                    case StepState.Pending:
                        return ThemePalette.NeutralBorder;
                    default:
                        if (_isCleanInstallActive && IsCurrentlyInstalled && Kind != StepKind.SmartCardService)
                            return ThemePalette.NeutralBorder;
                        return IsCurrentlyInstalled ? ThemePalette.GreenSoftBorder : ThemePalette.NeutralBorder;
                }
            }
        }

        public void RefreshPackageBindings()
        {
            OnPropertyChanged("IsPackageAvailable");
            OnPropertyChanged("RowOpacity");
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    public static class PeHelper
    {
        public const ushort IMAGE_FILE_MACHINE_I386 = 0x014c;
        public const ushort IMAGE_FILE_MACHINE_AMD64 = 0x8664;

        public static ushort GetPeArchitecture(string filePath)
        {
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var br = new BinaryReader(fs))
            {
                if (fs.Length < 64) return 0;
                if (br.ReadUInt16() != 0x5A4D) return 0;
                fs.Seek(0x3C, SeekOrigin.Begin);
                int peOffset = br.ReadInt32();
                if (peOffset <= 0 || peOffset + 6 > fs.Length) return 0;
                fs.Seek(peOffset, SeekOrigin.Begin);
                if (br.ReadUInt32() != 0x00004550) return 0;
                return br.ReadUInt16();
            }
        }

        public static int CompareFileVersions(string existingPath, string candidatePath)
        {
            try
            {
                var v1 = System.Diagnostics.FileVersionInfo.GetVersionInfo(existingPath);
                var v2 = System.Diagnostics.FileVersionInfo.GetVersionInfo(candidatePath);
                var ver1 = new Version(v1.FileMajorPart, v1.FileMinorPart, v1.FileBuildPart, v1.FilePrivatePart);
                var ver2 = new Version(v2.FileMajorPart, v2.FileMinorPart, v2.FileBuildPart, v2.FilePrivatePart);
                return ver1.CompareTo(ver2);
            }
            catch
            {
                return 0;
            }
        }
    }
}
