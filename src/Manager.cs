using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed class Manager
{
    private readonly DesktopClient client = new DesktopClient();
    private readonly Window window;
    private readonly Forms.NotifyIcon tray;
    private readonly Forms.ToolStripMenuItem connectionItem;
    private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch stats = Stopwatch.StartNew();
    private int frames;
    private readonly PreviewInput previewInput;
    private WriteableBitmap buffer;
    private int width = 1280, height = 720;

    private bool busy, refreshing, quitting, muted = true, checkingAudio, pollingStatus;
    private int child = -1;
    private int version;
    private System.Security.SecureString password;
    private static string DefaultHint { get { return Strings.TrayHint; } }

    private T Find<T>(string name) where T : class { return (T)window.FindName(name); }
    private Button Button(string name) { return Find<Button>(name); }
    private CheckBox Toggle(string name) { return Find<CheckBox>(name); }
    private void Label(string name, string text) { Find<TextBlock>(name).Text = text; }
    private void Hint(string text) { Find<Border>("StatusBadge").ToolTip = text; }
    private void Error(string text)
    {
        Hint(text);
        MessageBox.Show(window, text, "Agent Desktop", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    private static Brush Paint(string value) { return (Brush)new BrushConverter().ConvertFromString(value); }

    private Manager()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using (Stream markup = assembly.GetManifestResourceStream("Manager.xaml"))
            window = (Window)XamlReader.Load(markup);
        var icon = System.Drawing.Icon.ExtractAssociatedIcon(assembly.Location);
        window.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());
        window.Width = Math.Min(window.Width, SystemParameters.WorkArea.Width - 12);
        window.Height = Math.Min(window.Height, SystemParameters.WorkArea.Height - 8);
        window.Language = System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentUICulture.IetfLanguageTag);
        window.FontFamily = new FontFamily(Language.Font);
        Label("ManualTitle", Strings.AllowInput);
        Toggle("Manual").ToolTip = Strings.AllowInputHint;
        Button("Password").ToolTip = Strings.ChangePassword;
        window.Title = Strings.AdminTitle;
        Button("Reconnect").ToolTip = Strings.Reconnect;
        Button("Logoff").Content = Strings.SignOut;
        window.SizeChanged += delegate { Find<TextBlock>("Updated").Visibility = window.ActualWidth < (Language.Chinese ? 920 : 1040) ? Visibility.Collapsed : Visibility.Visible; };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Strings.ShowManager, null, delegate { Show(); });
        connectionItem = new Forms.ToolStripMenuItem(Strings.Connect, null, async delegate { await ConnectOrStop(); });
        menu.Items.Add(connectionItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Strings.Quit, null, async delegate { await Quit(); });
        tray = new Forms.NotifyIcon { Icon = icon, Text = "Agent Desktop", ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) {
            if (e.Button == Forms.MouseButtons.Left) Show();
        };
        window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            if (!quitting) { e.Cancel = true; window.Hide(); }
        };
        window.StateChanged += delegate { if (window.WindowState == WindowState.Minimized) window.Hide(); };
        Button("Audio").Click += async delegate { await CheckAudio(true); };
        SetupTools();
        Button("Password").Click += async delegate { await ChangePassword(); };
        Button("Connect").Click += async delegate { await ConnectOrStop(); };
        Button("Reconnect").Click += async delegate { await Reconnect(); };
        Button("Logoff").Click += async delegate { await Logoff(); };
        previewInput = new PreviewInput(Find<Border>("Surface"), client,
            () => client.Online && !busy && Toggle("Manual").IsChecked == true && Find<Image>("Preview").Source != null,
            () => new Size(width, height), Hint);
        Toggle("Manual").Unchecked += delegate { previewInput.Release(); Hint(Strings.ReadOnlyHint); };
        Toggle("Manual").Checked += delegate { Hint(Strings.InputHint); };
        window.Deactivated += delegate { previewInput.Release(); };
        window.IsVisibleChanged += delegate {
            if (!window.IsVisible)
            {
                previewInput.Release();
                Find<Image>("Preview").Source = null;
            }
            else if (client.Online) timer.Interval = TimeSpan.FromMilliseconds(16);
        };
        Find<Border>("Surface").GotKeyboardFocus += delegate { Hint(Strings.KeyboardHint); };
        Find<Border>("Surface").LostKeyboardFocus += delegate { Hint(DefaultHint); };
        Label("Parent", Strings.ParentSession(Session.Current));
        Hint(DefaultHint);
        timer.Tick += async delegate { await Refresh(); };
        Update();
        timer.Start();
    }

    private void Show()
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void AgentStatus()
    {
        tray.Text = "Agent Desktop / " + Find<TextBlock>("Status").Text;
    }

    private void AudioIcon(bool available)
    {
        Button("Audio").IsEnabled = available;
        Button("Audio").ToolTip = !available ? Strings.AudioUnavailable
            : muted ? Strings.Unmute : Strings.Mute;
        Find<System.Windows.Shapes.Path>("Silent").Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
        Find<System.Windows.Shapes.Path>("Playing").Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task CheckAudio(bool toggle)
    {
        if (checkingAudio || !client.Online || busy || quitting) return;
        int current = version;
        checkingAudio = true;
        try
        {
            var data = DesktopClient.Decode(await client.Request(Link.Encode(new { op = "audio", mute = toggle ? (bool?)!muted : null })));
            if (current != version || !client.Online) return;
            if (!(bool)data["ok"] || !(bool)data["remote"]) { AudioIcon(false); return; }
            muted = (bool)data["muted"];
            AudioIcon(true);
        }
        catch (Exception) { if (current == version) AudioIcon(false); }
        finally { checkingAudio = false; }
    }

    private void History(string operation, bool ok)
    {
        var list = Find<ListBox>("History");
        string time = DateTime.Now.ToString("HH:mm:ss");
        list.Items.Insert(0, new {
            Operation = operation, Time = time,
            Details = time + "  " + (ok ? Strings.Success : Strings.Failure) + "  " + operation,
            Color = ok ? "#0B795F" : "#B73842",
            Mark = ok ? "M1.5 6 L4.5 9 L10.5 3" : "M2.5 2.5 L9.5 9.5 M2.5 9.5 L9.5 2.5"
        });
        if (list.Items.Count > 200) list.Items.RemoveAt(200);
        Find<TextBlock>("NoHistory").Visibility = Visibility.Collapsed;
    }

    private void SetupTools()
    {
        Find<ListBox>("History").FontFamily = window.FontFamily;
        Label("HistoryTitle", Strings.CommandHistory);
        Label("NoHistory", Strings.EmptyHistory);
        Button("HistoryToggle").ToolTip = Strings.ToggleHistory;
        Button("Release").ToolTip = Strings.ReleaseHint;
        Button("Clear").Content = Strings.Clear;
        Button("Clear").Click += delegate {
            Find<ListBox>("History").Items.Clear();
            Find<TextBlock>("NoHistory").Visibility = Visibility.Visible;
        };
        Button("HistoryToggle").Click += delegate {
            var panel = Find<Border>("HistoryPanel");
            panel.Visibility = panel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        };
        client.CommandCompleted += (operation, ok) => window.Dispatcher.BeginInvoke(new Action(() => History(operation, ok)));
        Button("Release").Click += async delegate {
            previewInput.Release();
            try
            {
                var response = DesktopClient.Decode(await client.Request("{\"op\":\"release\"}"));
                History(Strings.ReleaseAll, (bool)response["ok"]);
            }
            catch (Exception e) { Error(e.Message); }
        };
        Button("Resolution").ToolTip = Strings.ResolutionHint;
        Button("Resolution").Click += delegate {
            var menu = new ContextMenu { FontFamily = window.FontFamily, PlacementTarget = Button("Resolution"), Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            foreach (string size in Session.Sizes)
            {
                var item = new MenuItem { Header = size.Replace("x", " × "), IsChecked = size == client.Resolution };
                item.Click += async delegate {
                    if (busy || client.Resolution == size) return;
                    client.Resolution = size;
                    Label("Metrics", size.Replace("x", " × "));
                    if (client.Online)
                    {
                        await ConnectOrStop();
                        if (!client.Online) await ConnectOrStop();
                    }
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
    }

    private async Task ChangePassword()
    {
        if (busy || quitting) return;
        System.Security.SecureString next;
        busy = true;
        try { next = Login.Ask(window); }
        catch (OperationCanceledException) { return; }
        finally { busy = false; }
        if (password != null) password.Dispose();
        password = next;
        if (client.Online)
        {
            await ConnectOrStop();
            if (!client.Online) await ConnectOrStop();
        }
    }

    private void Update()
    {
        bool online = client.Online && !busy;
        bool enabled;
        int? stateCode;
        try
        {
            enabled = Session.Enabled;
            child = Session.ReadChild(out stateCode);
        }
        catch (Exception e)
        {
            // A transient WTS failure must not terminate the tray or leave a
            // stale sign-out button targeting a previous session.
            child = -1;
            Button("Logoff").Visibility = Visibility.Collapsed;
            Button("Connect").IsEnabled = connectionItem.Enabled = online;
            Label("Child", Strings.ChildSession("—"));
            Hint(e.Message);
            return;
        }
        bool disconnected = child > 0 && stateCode == 4;
        bool occupied = child > 0 && !disconnected && !client.Online;
        string state = busy ? Strings.Working : online ? Strings.Connected : occupied ? Strings.InUse : disconnected ? Strings.Disconnected : enabled ? Strings.Offline : Strings.Disabled;
        Label("Status", state);
        Label("Child", Strings.ChildSession(child > 0 ? child.ToString() : "—"));
        Find<Border>("StatusBadge").Background = Paint(online ? "#E0F6EE" : "#EEF2F8");
        Find<TextBlock>("Status").Foreground = Paint(online ? "#08745A" : "#586B89");
        Button("Connect").Content = busy ? Strings.PleaseWait : online ? Strings.Disconnect : !enabled ? Strings.Enable : disconnected ? Strings.Resume : Strings.Connect;
        Button("Connect").IsEnabled = connectionItem.Enabled = !busy && !occupied;
        connectionItem.Text = (string)Button("Connect").Content;
        Button("Reconnect").Visibility = online ? Visibility.Visible : Visibility.Collapsed;
        Button("Logoff").Visibility = !busy && !online && disconnected ? Visibility.Visible : Visibility.Collapsed;
        Toggle("Manual").IsEnabled = online;
        Button("Password").IsEnabled = !busy;
        Button("Release").IsEnabled = online;
        Button("Resolution").IsEnabled = !busy;
        AudioIcon(false);
        if (!online)
        {
            previewInput.Release();
            Find<Image>("Preview").Source = null;
            previewInput.SetPointer(PointerShape.Arrow);
            Find<StackPanel>("Empty").Visibility = Visibility.Visible;
            Find<Border>("Surface").Background = Paint("#F1F5FE");
            Label("EmptyTitle", busy ? Strings.UpdatingSession : occupied ? Strings.Occupied :
                disconnected ? Strings.DesktopDisconnected : enabled ? Strings.DesktopOffline : Strings.EnableTitle);
            Label("EmptyNote", !enabled ? Strings.AdminRequired : Strings.PreviewHint);
            Label("Metrics", client.Resolution.Replace("x", " × "));
            Label("Updated", "");
            Label("Foreground", Strings.ForegroundApp("—"));
            Find<TextBlock>("Foreground").ToolTip = null;
        }
        timer.Interval = TimeSpan.FromMilliseconds(online && window.IsVisible ? 16 : 650);
        AgentStatus();
    }

    private async Task ConnectOrStop()
    {
        if (busy || quitting) return;
        busy = true;
        version++;
        bool failed = false;
        try
        {
            Update();
            if (client.Online)
            {
                await client.Stop();
                Hint(Strings.Retained);
            }
            else if (!Session.Enabled)
            {
                Show();
                if (MessageBox.Show(window, Strings.EnablePrompt, Strings.EnableCaption,
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                {
                    using (var p = Process.Start(new ProcessStartInfo(DesktopClient.Program, "enable") {
                        UseShellExecute = false, CreateNoWindow = true }))
                        await Task.Run(() => p.WaitForExit());
                    Hint(Session.Enabled ? Strings.EnableSuccess : Strings.EnableFailed);
                }
            }
            else
            {
                Hint(Strings.AwaitLogin);
                if (password == null) password = Login.Ask(window);
                await client.Start(password);
                Hint(DefaultHint);
            }
        }
        catch (OperationCanceledException) { failed = true; }
        catch (Exception e) { failed = true; Error(e.Message); }
        if (failed) await client.Stop();
        busy = false;
        Update();
    }

    private async Task Reconnect()
    {
        if (busy || quitting || !client.Online) return;
        busy = true;
        version++;
        bool failed = false;
        try
        {
            Update();
            await client.Reconnect();
            Hint(Strings.Restored);
        }
        catch (OperationCanceledException) { failed = true; }
        catch (Exception e) { failed = true; Error(e.Message); }
        if (failed) await client.Stop();
        busy = false;
        Update();
    }

    private async Task Logoff()
    {
        int id = child;
        if (busy || quitting || client.Online || id <= 0) return;
        busy = true;
        try
        {
            if (MessageBox.Show(window, Strings.SignOutPrompt(id), Strings.SignOutTitle,
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Update();
            await Task.Run(() => Session.LogOffDisconnectedChild(id));
            Hint(Strings.SignedOut);
        }
        catch (Exception e) { Error(e.Message); }
        finally { busy = false; Update(); }
    }

    // Never hold up the frame pump behind a long UIA scan or a timed input.
    // Keep at most one status request active per manager.
    private async void PollStatus(int current)
    {
        if (pollingStatus) return;
        pollingStatus = true;
        try
        {
            await CheckAudio(false);
            if (current != version || !client.Online || busy || !window.IsVisible) return;
            var info = DesktopClient.Decode(await client.Request("{\"op\":\"info\"}"));
            if (current != version || !client.Online || busy) return;
            string process = (bool)info["ok"] ? (string)info["process"] : "—";
            bool restricted = (bool)info["ok"] && (bool)info["inputRestricted"];
            string display = restricted ? Strings.RestrictedApp(process) : Strings.ForegroundApp(process);
            Label("Foreground", display);
            Find<TextBlock>("Foreground").ToolTip = restricted ? Strings.AdminInputBlocked : display;
        }
        catch (Exception e) { if (current == version) Hint(e.Message); }
        finally { pollingStatus = false; }
    }

    private async Task Refresh()
    {
        if (busy || refreshing || quitting) return;
        refreshing = true;
        int current = version;
        try
        {
            if (!client.Online) { Update(); return; }
            if (client.Exited)
            {
                busy = true;
                version++;
                try { await client.Stop(); }
                finally { busy = false; Update(); }
                Hint(Strings.ConnectionEnded);
                return;
            }
            timer.Interval = TimeSpan.FromMilliseconds(window.IsVisible ? 16 : 650);
            if (stats.ElapsedMilliseconds >= 1000)
            {
                AgentStatus();
                if (window.IsVisible)
                {
                    Label("Updated", Math.Round(frames * 1000.0 / stats.ElapsedMilliseconds) + " FPS");
                    PollStatus(current);
                }
                stats.Restart();
                frames = 0;
            }
            if (!window.IsVisible) return;
            var channel = client.Preview;
            BitmapSource frame;
            PointerShape pointer = PointerShape.Arrow;
            if (channel != null && channel.Ready)
            {
                byte[] pixels = await channel.Read();
                if (current != version) return;
                pointer = (PointerShape)pixels[pixels.Length - 1];
                width = channel.Width;
                height = channel.Height;
                if (buffer == null || buffer.PixelWidth != width || buffer.PixelHeight != height)
                    buffer = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                buffer.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
                frame = buffer;
            }
            else
            {
                string line = await client.Request("{\"op\":\"preview\"}");
                frame = await Task.Run(() => {
                    if (!line.StartsWith("JPEG ", StringComparison.Ordinal)) throw new IOException(Strings.PreviewUnavailable);
                    using (var stream = new MemoryStream(Convert.FromBase64String(line.Substring(5))))
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        return bitmap;
                    }
                });
            }
            if (current != version || !window.IsVisible) return;
            // Use the displayed frame, including JPEG fallback, as the sole
            // source of input dimensions. A status reply may describe a newer frame.
            width = frame.PixelWidth;
            height = frame.PixelHeight;
            if (Find<Image>("Preview").Source == null)
            {
                Find<StackPanel>("Empty").Visibility = Visibility.Collapsed;
                Find<Border>("Surface").Background = Paint("#17233B");
            }
            frames++;
            Find<Image>("Preview").Source = frame;
            previewInput.SetPointer(pointer);
            Label("Metrics", width + " × " + height);

        }
        catch (Exception e)
        {
            if (current == version)
            {
                previewInput.Release();
                Find<Image>("Preview").Source = null;
                previewInput.SetPointer(PointerShape.Arrow);
                Label("Updated", Strings.NoFrame);
                Hint(e.Message);
            }
        }
        finally { refreshing = false; }
    }

    private async Task Quit()
    {
        if (quitting) return;
        if (busy) { Show(); Hint(Strings.BusyHint); return; }
        quitting = true;
        timer.Stop();
        version++;
        previewInput.Release();
        tray.Visible = false;
        await client.Stop();
        if (password != null) password.Dispose();
        tray.Dispose();
        window.Close();
        Application.Current.Shutdown();
    }

    [STAThread]
    public static int Main()
    {
        try
        {
            if (!Privileges.Administrator) throw new UnauthorizedAccessException(Strings.AdminStartFailed);
            bool first;
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\AgentDesktop.Show", out first))
            {
                if (!first) { signal.Set(); return 0; }
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var manager = new Manager();
                var watcher = ThreadPool.RegisterWaitForSingleObject(signal, delegate {
                    application.Dispatcher.BeginInvoke(new Action(manager.Show));
                }, null, -1, false);
                manager.Show();
                application.Run();
                watcher.Unregister(null);
            }
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show(Strings.AdminStartFailed, "Agent Desktop", MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }
        catch (Exception e)
        {
            MessageBox.Show(e.ToString(), "Agent Desktop", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
