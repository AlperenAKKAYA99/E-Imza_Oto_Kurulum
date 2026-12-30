using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;

namespace EImzaOtoKurulum
{
    public static class AppEntry
    {
        private static Mutex _singleInstanceMutex;

        [STAThread]
        public static void Main(string[] args)
        {
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "Local\\EImzaTR_OtoKurulum_SingleInstance_v3", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("E-İmza Kurulum Yardımcısı zaten açık.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');

            var app = new Application();
            app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
            {
                MessageBox.Show("Beklenmeyen bir hata oluştu:\n" + e.Exception.Message, "E-İmza Kurulum Yardımcısı", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };

            Window window = LoadWindowFromEmbeddedXaml();
            var vm = new MainViewModel(app.Dispatcher, baseDir);
            window.DataContext = vm;

            var headerArea = window.FindName("HeaderDragArea") as Border;
            if (headerArea != null)
            {
                headerArea.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ClickCount == 2)
                    {
                        window.WindowState = window.WindowState == WindowState.Maximized
                            ? WindowState.Normal
                            : WindowState.Maximized;
                    }
                    else if (e.ButtonState == MouseButtonState.Pressed)
                    {
                        window.DragMove();
                    }
                };
            }

            var btnMin = window.FindName("BtnMinimize") as Button;
            if (btnMin != null)
            {
                btnMin.Click += delegate { window.WindowState = WindowState.Minimized; };
            }

            Action tryCloseWindow = delegate
            {
                if (vm.IsRunning)
                {
                    var r = MessageBox.Show(
                        "Kurulum şu anda devam ediyor. Yine de kapatmak istiyor musunuz?",
                        "Kurulum Devam Ediyor",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (r != MessageBoxResult.Yes) return;
                }
                window.Close();
            };

            var btnClose = window.FindName("BtnClose") as Button;
            if (btnClose != null)
            {
                btnClose.Click += delegate { tryCloseWindow(); };
            }

            var btnCloseLater = window.FindName("BtnCloseLater") as Button;
            if (btnCloseLater != null)
            {
                btnCloseLater.Click += delegate { tryCloseWindow(); };
            }

            var bodyScroller = window.FindName("MainBodyScroller") as ScrollViewer;
            if (bodyScroller != null)
            {
                vm.OnAdvancedExpandedAction = delegate { bodyScroller.ScrollToBottom(); };
            }

            app.Run(window);
        }

        private static Window LoadWindowFromEmbeddedXaml()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream("MainWindow.xaml"))
            {
                if (stream == null)
                    throw new InvalidOperationException("MainWindow.xaml kaynağı yüklenemedi.");
                return (Window)XamlReader.Load(stream);
            }
        }
    }
}
