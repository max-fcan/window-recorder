using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

[assembly: AssemblyTitle("Window Recorder")]
[assembly: AssemblyProduct("Window Recorder")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace WindowRecorder
{
    class WindowItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public IntPtr Handle;
        string title; ImageSource thumb, icon;
        public string Title { get { return title; } set { if (title != value) { title = value; Changed("Title"); } } }
        public ImageSource Icon { get { return icon; } set { icon = value; Changed("Icon"); } }
        public ImageSource Thumb { get { return thumb; } set { thumb = value; Changed("Thumb"); Changed("IconVisibility"); } }
        public Visibility IconVisibility { get { return thumb == null ? Visibility.Visible : Visibility.Collapsed; } }
        void Changed(string n) { var p = PropertyChanged; if (p != null) p(this, new PropertyChangedEventArgs(n)); }
    }

    class App
    {
        const string AppTitle = "Window Recorder";
        readonly ObservableCollection<WindowItem> items = new ObservableCollection<WindowItem>();
        readonly string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), AppTitle);
        readonly DispatcherTimer listTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        readonly DispatcherTimer pillTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        Window main, pill;
        ListBox list;
        Button record;
        Recorder recorder;
        string lastFile;
        bool hotkey, closing, loadingThumbs;

        [STAThread]
        static void Main()
        {
            bool first;
            using (new Mutex(true, "WindowRecorder.SingleInstance", out first))
            {
                if (!first)
                {
                    IntPtr h = Native.FindWindow(null, AppTitle);
                    if (h != IntPtr.Zero && Native.IsWindowVisible(h))
                    {
                        if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
                        Native.SetForegroundWindow(h);
                    }
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                new App().Open();
                app.Run();
            }
        }

        static Window Load(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return (Window)XamlReader.Load(s);
        }

        T Get<T>(string name) where T : class { return main.FindName(name) as T; }

        void Open()
        {
            main = Load("Main.xaml");
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                main.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            list = Get<ListBox>("List");
            record = Get<Button>("Record");
            list.ItemsSource = items;
            list.SelectionChanged += delegate { UpdateRecord(); };
            list.MouseDoubleClick += delegate(object o, MouseButtonEventArgs e)
            {
                if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) != null) StartSelected();
            };
            record.Click += delegate { StartSelected(); };
            Get<Button>("Folder").Click += delegate { Directory.CreateDirectory(folder); Process.Start(folder); };
            Get<Button>("NoticeClose").Click += delegate { Get<Border>("Notice").Visibility = Visibility.Collapsed; };
            Get<Button>("NoticePlay").Click += delegate { if (File.Exists(lastFile)) Process.Start(lastFile); };
            Get<Button>("NoticeShow").Click += delegate { Process.Start("explorer.exe", "/select,\"" + lastFile + "\""); };

            main.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(main).Handle;
                int on = 1;
                Native.DwmSetWindowAttribute(h, 20, ref on, 4); // dark title bar
                hotkey = Native.RegisterHotKey(h, 1, 0x4000 | 1 | 2, 0x52); // Ctrl+Alt+R
                HwndSource.FromHwnd(h).AddHook(Hook);
            };
            main.Activated += delegate { RefreshList(true); };
            main.Closed += delegate { Application.Current.Shutdown(); };
            listTimer.Tick += delegate { if (main.WindowState != WindowState.Minimized) RefreshList(false); };
            pillTimer.Tick += delegate { UpdatePill(); };
            UpdateRecord();
            main.Show();
            listTimer.Start();
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312)
            {
                if (recorder != null) StopRecording();
                else
                {
                    IntPtr f = Native.GetForegroundWindow();
                    if (Native.IsAppWindow(f)) Start(f); else StartSelected();
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        void UpdateRecord()
        {
            var sel = list.SelectedItem as WindowItem;
            record.IsEnabled = sel != null && recorder == null;
            Get<TextBlock>("Hint").Text = hotkey || !main.IsLoaded
                ? "Ctrl+Alt+R records the window you're using. Press it again to stop."
                : "Ctrl+Alt+R is used by another app, so use the buttons.";
        }

        void Notify(string text, bool file)
        {
            Get<TextBlock>("NoticeText").Text = text;
            Get<Button>("NoticePlay").Visibility = Get<Button>("NoticeShow").Visibility = file ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("Notice").Visibility = Visibility.Visible;
        }

        // ---- window list ----

        void RefreshList(bool allThumbs)
        {
            if (recorder != null) return;
            List<IntPtr> now = Native.AppWindows();
            foreach (WindowItem gone in items.Where(i => !now.Contains(i.Handle)).ToList()) items.Remove(gone);
            foreach (IntPtr h in now)
            {
                WindowItem item = items.FirstOrDefault(i => i.Handle == h);
                if (item == null) items.Add(item = new WindowItem { Handle = h });
                item.Title = Native.Title(h);
            }
            Get<TextBlock>("Empty").Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (loadingThumbs) return;
            List<WindowItem> todo = items.Where(i => allThumbs || i.Icon == null).ToList();
            if (todo.Count == 0) return;
            loadingThumbs = true;
            Task.Run(delegate
            {
                foreach (WindowItem i in todo)
                {
                    WindowItem item = i;
                    ImageSource icon = item.Icon ?? LoadIcon(item.Handle), thumb = Snapshot(item.Handle);
                    main.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (item.Icon == null) item.Icon = icon;
                        if (thumb != null) item.Thumb = thumb;
                    }));
                }
            }).ContinueWith(delegate { loadingThumbs = false; });
        }

        static ImageSource LoadIcon(IntPtr h)
        {
            try
            {
                using (Process p = Process.GetProcessById(Native.Pid(h)))
                using (System.Drawing.Icon i = System.Drawing.Icon.ExtractAssociatedIcon(p.MainModule.FileName))
                    return Freeze(Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()));
            }
            catch (Exception) // protected or elevated process: use the generic icon
            {
                return Freeze(Imaging.CreateBitmapSourceFromHIcon(System.Drawing.SystemIcons.Application.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()));
            }
        }

        static ImageSource Snapshot(IntPtr h)
        {
            Native.RECT r;
            if (Native.IsIconic(h) || Native.IsHungAppWindow(h) || !Native.GetWindowRect(h, out r)) return null;
            int w = r.R - r.L, t = r.B - r.T;
            if (w < 8 || t < 8 || w > 10000 || t > 10000) return null;
            using (var full = new System.Drawing.Bitmap(w, t))
            {
                using (var g = System.Drawing.Graphics.FromImage(full))
                {
                    IntPtr dc = g.GetHdc();
                    bool ok = Native.PrintWindow(h, dc, 2);
                    g.ReleaseHdc(dc);
                    if (!ok) return null;
                }
                double k = Math.Min(1, 520.0 / w);
                using (var small = new System.Drawing.Bitmap(full, Math.Max(1, (int)(w * k)), Math.Max(1, (int)(t * k))))
                {
                    IntPtr hb = small.GetHbitmap();
                    try { return Freeze(Imaging.CreateBitmapSourceFromHBitmap(hb, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions())); }
                    finally { Native.DeleteObject(hb); }
                }
            }
        }

        static ImageSource Freeze(BitmapSource b) { b.Freeze(); return b; }

        // ---- recording ----

        void StartSelected()
        {
            var sel = list.SelectedItem as WindowItem;
            if (sel != null) Start(sel.Handle);
        }

        void Start(IntPtr h)
        {
            if (recorder != null) return;
            if (!Native.IsWindow(h)) { RefreshList(false); return; }
            string name = Native.Title(h);
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
            name = name.Trim();
            if (name.Length > 60) name = name.Substring(0, 60).Trim();
            string file = System.IO.Path.Combine(folder, name + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".mp4");

            recorder = new Recorder();
            recorder.Finished += delegate(string path, string message)
            {
                main.Dispatcher.BeginInvoke(new Action(delegate { Done(path, message); }));
            };
            Get<Border>("Notice").Visibility = Visibility.Collapsed;
            main.Hide();
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            Native.SetForegroundWindow(h);
            ShowPill();
            recorder.Start(h, Get<CheckBox>("Smooth").IsChecked == true ? 60 : 30,
                Get<CheckBox>("Sound").IsChecked == true, Get<CheckBox>("Mic").IsChecked == true, file);
        }

        void ShowPill()
        {
            pill = Load("Pill.xaml");
            pill.Icon = main.Icon;
            ((Button)pill.FindName("Stop")).Click += delegate { StopRecording(); };
            pill.MouseLeftButtonDown += delegate { pill.DragMove(); };
            pill.Closing += delegate(object o, CancelEventArgs e) { if (!closing) { e.Cancel = true; StopRecording(); } };
            pill.Loaded += delegate
            {
                pill.Left = SystemParameters.WorkArea.Right - pill.ActualWidth - 20;
                pill.Top = SystemParameters.WorkArea.Top + 20;
            };
            closing = false;
            pill.Show();
            pillTimer.Start();
        }

        void UpdatePill()
        {
            if (recorder == null || pill == null || !((Button)pill.FindName("Stop")).IsEnabled) return;
            TimeSpan t = recorder.Elapsed;
            if (t > TimeSpan.Zero) ((TextBlock)pill.FindName("Time")).Text = t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
            ((Ellipse)pill.FindName("Dot")).Opacity = t.Milliseconds < 500 ? 1 : 0.35;
        }

        void StopRecording()
        {
            if (recorder == null) return;
            ((Button)pill.FindName("Stop")).IsEnabled = false;
            ((TextBlock)pill.FindName("Time")).Text = "Saving";
            recorder.Stop();
        }

        void Done(string path, string message)
        {
            pillTimer.Stop();
            closing = true;
            pill.Close();
            pill = null;
            recorder = null;
            lastFile = path;
            Notify(path != null ? (message != null ? message + " " : "") + "Saved " + System.IO.Path.GetFileName(path) : message, path != null);
            main.Show();
            main.Activate();
            UpdateRecord();
        }
    }
}
