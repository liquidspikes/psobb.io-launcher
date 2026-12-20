using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;

namespace PsobbLauncher
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            InitServers();
        }
        /// <summary>
        /// Applies a dropped-in psobb.pat in the given install directory, if
        /// present: backs up the current psobb.exe to psobb.exe.bak, then
        /// promotes psobb.pat -> psobb.exe. Per-install, called at launch-time
        /// against the selected profile's resolved game dir (see LaunchButton_Click).
        /// Returns false only if a pat was present but applying it failed, so
        /// the caller can surface the error and not launch a half-swapped state.
        /// No pat present => returns true (nothing to do).
        /// </summary>
        private static bool ApplyPatchIfPresent(string gameDir, out string? error)
        {
            error = null;
            try
            {
                string patPath = Path.Combine(gameDir, "psobb.pat");
                if (!File.Exists(patPath))
                    return true;  // nothing to apply

                string exePath = Path.Combine(gameDir, "psobb.exe");
                string bakPath = Path.Combine(gameDir, "psobb.exe.bak");

                if (File.Exists(bakPath))
                    File.Delete(bakPath);

                if (File.Exists(exePath))
                    File.Move(exePath, bakPath);

                File.Move(patPath, exePath);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Debug.WriteLine("Failed to apply psobb.pat update: " + ex.Message);
                return false;
            }
        }
        private readonly ServerStore _store = new();
        private CaptureService? _capture;
        private ServerProfile? _selectedServer;

        private void InitServers()
        {
            _store.Load();
            _store.SeedDefaultsIfFirstRun();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                _capture = new CaptureService(_store);

            RefreshServerCombo();
        }

        private void RefreshServerCombo()
        {
            ServerCombo.ItemsSource = _store.Servers.Select(s => s.Name).ToList();

            if (_store.Servers.Count > 0)
                ServerCombo.SelectedIndex = 0;
        }

        private void ServerCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            int idx = ServerCombo.SelectedIndex;
            _selectedServer = (idx >= 0 && idx < _store.Servers.Count)
                ? _store.Servers[idx]
                : null;
        }

        private async void AddServerButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            var dlg = new AddServerDialog();
            var profile = await dlg.ShowDialog<ServerProfile?>(this);
            if (profile is null)
                return;

            _store.AddOrUpdate(profile);
            RefreshServerCombo();
            ServerCombo.SelectedIndex = _store.Servers.FindIndex(s => s.Id == profile.Id);
            StatusText.Text = $"Added server: {profile.Name}";
        }
        private async void EditServerButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_selectedServer is null)
            {
                StatusText.Text = "Select a server to edit.";
                return;
            }

            var dlg = new AddServerDialog(_selectedServer);
            var result = await dlg.ShowDialog<ServerProfile?>(this);
            if (result is null)
                return;

            _store.AddOrUpdate(result); // same Id, so updates in place
            RefreshServerCombo();
            ServerCombo.SelectedIndex = _store.Servers.FindIndex(s => s.Id == result.Id);
            StatusText.Text = $"Updated server: {result.Name}";
        }

        private void DeleteServerButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_selectedServer is null)
            {
                StatusText.Text = "Select a server to delete.";
                return;
            }

            string name = _selectedServer.Name;
            _store.Remove(_selectedServer.Id);
            _selectedServer = null;
            RefreshServerCombo();
            StatusText.Text = $"Deleted server: {name}";
        }
        private void CaptureButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                StatusText.Text = "Credential capture is Windows-only.";
                return;
            }
            if (_selectedServer is null)
            {
                StatusText.Text = "Select a server first.";
                return;
            }
            if (_selectedServer.AuthMode == AuthMode.Hangame)
            {
                StatusText.Text = "Hangame credentials are managed in EDIT, not captured from the registry.";
                return;
            }

            bool ok = _capture!.CaptureCurrentLogin(_selectedServer);
            StatusText.Text = ok
                ? $"Captured login for {_selectedServer.Name}."
                : "No login found. Launch this server and log in once first.";
        }
        /// <summary>
        /// Locates psobb.exe for the given profile. If the profile sets a
        /// custom InstallPath, that directory is used (and is authoritative —
        /// no fallback, so a misconfigured path fails clearly). Otherwise
        /// falls back to the launcher's own dir, then the parent dir.
        /// Returns the exe path and sets gameDir to its directory, or null
        /// if not found.
        /// </summary>
        private static string? ResolveGameExe(ServerProfile? profile, out string gameDir)
        {
            // Per-profile install dir takes precedence when set.
            if (profile is { HasCustomInstallPath: true })
            {
                gameDir = profile.InstallPath!;
                string customExe = Path.Combine(gameDir, "psobb.exe");
                return File.Exists(customExe) ? customExe : null;
            }

            string root = AppDomain.CurrentDomain.BaseDirectory;
            gameDir = root;

            string exePath = Path.Combine(root, "psobb.exe");
            if (File.Exists(exePath))
                return exePath;

            string parentExe = Path.GetFullPath(Path.Combine(root, "..", "psobb.exe"));
            if (File.Exists(parentExe))
            {
                gameDir = Path.GetDirectoryName(parentExe) ?? root;
                return parentExe;
            }

            return null;
        }
        /// <summary>
        /// Resolves the game directory for a profile, mirroring ResolveGameExe's
        /// precedence but WITHOUT requiring psobb.exe to exist — settings may be
        /// edited before the exe is confirmed. Used to point SettingsWindow at
        /// the correct per-install config location.
        /// </summary>
        private static string ResolveGameDir(ServerProfile? profile)
        {
            if (profile is { HasCustomInstallPath: true })
                return profile.InstallPath!;

            string root = AppDomain.CurrentDomain.BaseDirectory;
            if (!File.Exists(Path.Combine(root, "psobb.exe"))
                && File.Exists(Path.Combine(root, "..", "psobb.exe")))
                root = Path.GetFullPath(Path.Combine(root, ".."));
            return root;
        }
        private void LaunchButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? exePath = ResolveGameExe(_selectedServer, out string root);
                if (exePath is null)
                {
                    if (_selectedServer is { HasCustomInstallPath: true })
                        StatusText.Text =
                            $"psobb.exe not found in this profile's install path:\n{_selectedServer.InstallPath}";
                    else
                        StatusText.Text = "psobb.exe not found next to the launcher.";

                    Debug.WriteLine("psobb.exe not found.");
                    return;
                }

                // Apply a per-install psobb.pat if one was dropped in this
                // profile's game dir. Abort the launch if the swap fails, so we
                // never start a half-patched install.
                if (!ApplyPatchIfPresent(root, out string? patchError))
                {
                    StatusText.Text = $"Failed to apply psobb.pat: {patchError}";
                    return;
                }

                // Write the selected server's psobb.cfg on all platforms (Windows + Wine).
                if (_selectedServer != null)
                {
                    PsobbConfig.WriteForProfile(root, _selectedServer);
                }

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    // Force WINDOW_MODE=1 in registry so the game launches windowed
                    using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\SonicTeam\PSOBB"))
                    {
                        if (key != null) key.SetValue("WINDOW_MODE", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    }

                    if (_selectedServer != null && _selectedServer.AuthMode == AuthMode.Hangame)
                    {
                        // Refuse to drop plaintext hangame.ini if Hangame.asi isn't installed to consume & delete it.
                        bool hasHangameAsi = File.Exists(Path.Combine(root, "patches", "Hangame.asi"))
                            || File.Exists(Path.Combine(root, "Hangame.asi"));
                        if (!hasHangameAsi)
                        {
                            DeleteStaleHangameHandoff(root);
                            StatusText.Text = "Hangame.asi not found in patches/ or game folder; cannot launch Hangame profile.";
                            return;
                        }

                        // Hangame path: bypass the registry entirely. Drop creds for
                        // the ASI to consume; the ASI deletes the file on load.
                        WriteHangameHandoff(root, _selectedServer);
                    }
                    else
                    {
                        // Clean up any leftover hangame.ini from an earlier Hangame attempt.
                        DeleteStaleHangameHandoff(root);

                        // Standard path: replay saved credentials, or clear cached password
                        // so an uncaptured profile doesn't reuse another server's login.
                        if (_selectedServer is null || _capture?.ApplyCredentials(_selectedServer) != true)
                        {
                            PsoRegistry.ClearPassword();
                        }
                    }

                    ProcessStartInfo psi = new ProcessStartInfo(exePath);
                    psi.WorkingDirectory = root;
                    Process.Start(psi);
                }
                else
                {
                    DeleteStaleHangameHandoff(root);

                    // Launch with Wine on Mac/Linux
                    ProcessStartInfo psi = new ProcessStartInfo("wine");
                    psi.Arguments = $"\"{exePath}\"";
                    psi.WorkingDirectory = root;
                    Process.Start(psi);
                }

                if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.Shutdown();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to launch psobb.exe: " + ex.Message);
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            string gameDir = ResolveGameDir(_selectedServer);
            SettingsWindow settings = new SettingsWindow(gameDir);
            settings.ShowDialog(this);
        }
        private static void WriteHangameHandoff(string gameDir, ServerProfile p)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return;
            if (p.HangameProtectedPassword is not { Length: > 0 })
                return;

            // Decrypt only at the moment of launch; keep the plaintext window tight.
            byte[] plain = CredentialProtector.Unprotect(p.HangameProtectedPassword);
            string password = System.Text.Encoding.UTF8.GetString(plain);
            Array.Clear(plain, 0, plain.Length);

            string path = Path.Combine(gameDir, "hangame.ini");
            string contents =
                "[hangame]\r\n" +
                $"username={p.HangameUsername}\r\n" +
                $"password={password}\r\n";

            // Write with restrictive intent; the ASI deletes this on load.
            File.WriteAllText(path, contents);
        }

        private static void DeleteStaleHangameHandoff(string gameDir)
        {
            try
            {
                string path = Path.Combine(gameDir, "hangame.ini");
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to delete stale hangame.ini: " + ex.Message);
            }
        }
        private void WebsiteButton_Click(object sender, RoutedEventArgs e)
        {
            try { 
                var url = "https://psobb.io";
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                {
                    Process.Start("xdg-open", url);
                }
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    Process.Start("open", url);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to open website: " + ex.Message);
            }
        }

        private void ModsButton_Click(object sender, RoutedEventArgs e)
        {
            ModsWindow modsWindow = new ModsWindow();
            modsWindow.ShowDialog(this);
        }

        private void EventsButton_Click(object sender, RoutedEventArgs e)
        {
            EventsWindow eventsWindow = new EventsWindow();
            eventsWindow.ShowDialog(this);
        }

        private async void TeamFlagButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog();
            dialog.Title = "Select Team Flag Image";
            dialog.Filters.Add(new FileDialogFilter { Name = "Images", Extensions = { "png", "jpg", "jpeg", "bmp" } });
            dialog.AllowMultiple = false;

            var result = await dialog.ShowAsync(this);
            if (result != null && result.Length > 0)
            {
                string sourcePath = result[0];
                try
                {
                    // Route the team flag into the selected profile's install,
                    // so flag.bmp lands in the right install for custom-path
                    // profiles instead of the launcher's own dir.
                    string root = ResolveGameDir(_selectedServer);
                    string teamFlagDir = Path.Combine(root, "teamflag");
                    
                    if (!Directory.Exists(teamFlagDir))
                        Directory.CreateDirectory(teamFlagDir);
              
                    string targetPath = Path.Combine(teamFlagDir, "flag.bmp");

                    // Load the image with Avalonia
                    using (var sourceBitmap = new Avalonia.Media.Imaging.Bitmap(sourcePath))
                    {
                        // Create a 32x32 scaled version (High Quality)
                        using (var scaledBitmap = sourceBitmap.CreateScaledBitmap(new Avalonia.PixelSize(32, 32), Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality))
                        {
                            // We need to write a simple 32-bit BMP file
                            int width = 32;
                            int height = 32;
                            int bpp = 32;
                            int dataSize = width * height * (bpp / 8);
                            int fileSize = 54 + dataSize;

                            byte[] bmpFile = new byte[fileSize];
                            
                            // BITMAPFILEHEADER
                            bmpFile[0] = (byte)'B'; bmpFile[1] = (byte)'M';
                            BitConverter.GetBytes(fileSize).CopyTo(bmpFile, 2);
                            BitConverter.GetBytes(54).CopyTo(bmpFile, 10); // DataOffset
                            
                            // BITMAPINFOHEADER
                            BitConverter.GetBytes(40).CopyTo(bmpFile, 14); // InfoHeaderSize
                            BitConverter.GetBytes(width).CopyTo(bmpFile, 18);
                            BitConverter.GetBytes(-height).CopyTo(bmpFile, 22); // Negative height for top-down
                            BitConverter.GetBytes((short)1).CopyTo(bmpFile, 26); // Planes
                            BitConverter.GetBytes((short)bpp).CopyTo(bmpFile, 28); // BPP
                            BitConverter.GetBytes(dataSize).CopyTo(bmpFile, 34); // ImageSize
                            
                            // Copy Pixel Data via RenderTargetBitmap
                            using (var renderTarget = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(width, height), new Avalonia.Vector(96, 96)))
                            {
                                using (var ctx = renderTarget.CreateDrawingContext())
                                {
                                    ctx.DrawImage(scaledBitmap, new Avalonia.Rect(0, 0, width, height));
                                }
                                
                                // Copy the raw bytes directly
                                unsafe
                                {
                                    fixed (byte* ptr = &bmpFile[54])
                                    {
                                        renderTarget.CopyPixels(new Avalonia.PixelRect(0, 0, width, height), (IntPtr)ptr, dataSize, width * 4);
                                    }
                                }
                            }
                            
                            File.WriteAllBytes(targetPath, bmpFile);
                        }
                    }
                    
                    // Show a quick success dialog (or we can just be silent/use a label)
                    var msg = new Window { Title = "Success", Width = 300, Height = 100, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                    msg.Content = new TextBlock { Text = "Team Flag has been updated successfully!", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                    await msg.ShowDialog(this);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Error processing team flag: " + ex.Message);
                }
            }
        }

        private void TitleBar_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        }
       
    }
}
