using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using iNKORE.UI.WPF.Modern.Controls;
using Newtonsoft.Json;

namespace RobloxClientDownloader
{
    public partial class MainWindow : Window
    {
        private string targetVersion = "latest";
        private bool targetChangeWait = false;

        private string versionListUrl = "https://rbx.renjin.tech/v1/history/Windows";
        private List<string> versions = new List<string>();

        private string exploitListUrl = "https://weao.xyz/api/status/exploits";
        private Dictionary<string, string> exploitVersions = new Dictionary<string, string>();

        private string rbxHost = "https://setup-aws.rbxcdn.com";
        private Dictionary<string, string> extractRoots = new Dictionary<string, string>
        {
            { "RobloxApp.zip", "" },
            { "redist.zip", "" },
            { "shaders.zip", "shaders/" },
            { "ssl.zip", "ssl/" },
            { "WebView2.zip", "" },
            { "WebView2RuntimeInstaller.zip", "WebView2RuntimeInstaller/" },
            { "content-avatar.zip", "content/avatar/" },
            { "content-configs.zip", "content/configs/" },
            { "content-fonts.zip", "content/fonts/" },
            { "content-sky.zip", "content/sky/" },
            { "content-sounds.zip", "content/sounds/" },
            { "content-textures2.zip", "content/textures/" },
            { "content-models.zip", "content/models/" },
            { "content-platform-fonts.zip", "PlatformContent/pc/fonts/" },
            { "content-platform-dictionaries.zip", "PlatformContent/pc/shared_compression_dictionaries/" },
            { "content-terrain.zip", "PlatformContent/pc/terrain/" },
            { "content-textures3.zip", "PlatformContent/pc/textures/" },
            { "extracontent-luapackages.zip", "ExtraContent/LuaPackages/" },
            { "extracontent-translations.zip", "ExtraContent/translations/" },
            { "extracontent-models.zip", "ExtraContent/models/" },
            { "extracontent-textures.zip", "ExtraContent/textures/" },
            { "extracontent-places.zip", "ExtraContent/places/" }
        };

        private string versionPath;
        private Stopwatch sw;
        private readonly SemaphoreSlim _downloadSemaphore = new SemaphoreSlim(5);

        public MainWindow()
        {
            InitializeComponent();
        }

        private void log(string log, Color? color = null)
        {
            string timestamp = $"[{DateTime.Now:HH:mm:ss}] ";
            Paragraph paragraph = new Paragraph();
            Run timestampRun = new Run(timestamp) { Foreground = Brushes.White };
            Run logRun = new Run(log) { Foreground = new SolidColorBrush(color ?? Color.FromRgb(255, 255, 255)) };
            paragraph.Inlines.Add(timestampRun);
            paragraph.Inlines.Add(logRun);
            log_panel.Document.Blocks.Add(paragraph);
            log_panel.ScrollToEnd();
        }

        private async Task<List<string>> GetVersionList()
        {
            try
            {
                using HttpClient client = new HttpClient();
                HttpResponseMessage response = await client.GetAsync(versionListUrl);

                if (!response.IsSuccessStatusCode)
                {
                    log($"Failed to fetch version list. Status code: {response.StatusCode}", Color.FromRgb(255, 0, 0));
                    return null;
                }

                string responseBody = await response.Content.ReadAsStringAsync();
                List<VersionInfo> versionList = JsonConvert.DeserializeObject<List<VersionInfo>>(responseBody);

                if (versionList == null)
                {
                    log("Version list is null after deserialization.", Color.FromRgb(255, 0, 0));
                    return null;
                }

                foreach (var versionInfo in versionList)
                {
                    if (versionInfo.binary == "windowsplayer" && long.Parse(versionInfo.luau[1]) >= 501)
                    {
                        versions.Add(versionInfo.version);
                    }
                }
                return versions;
            }
            catch (Exception ex)
            {
                log($"Error fetching version list: {ex.Message}", Color.FromRgb(255, 0, 0));
                return null;
            }
        }

        private async Task<Dictionary<string, string>> GetExploitVersionList()
        {
            using HttpClient client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "WEAO-3PService");

            HttpResponseMessage response = await client.GetAsync(exploitListUrl);

            if (!response.IsSuccessStatusCode)
            {
                log($"Failed to fetch exploits list. Status code: {response.StatusCode}", Color.FromRgb(255, 0, 0));
                return null;
            }

            string responseBody = await response.Content.ReadAsStringAsync();
            List<ExploitInfo> exploits = JsonConvert.DeserializeObject<List<ExploitInfo>>(responseBody);

            if (exploits == null)
            {
                log("Exploits list is null after deserialization.", Color.FromRgb(255, 0, 0));
                return null;
            }

            foreach (var expInfo in exploits)
            {
                if (expInfo.platform == "Windows")
                    exploitVersions.Add(expInfo.title, expInfo.rbxversion);
            }

            return exploitVersions;
        }

        private async Task<string> fetchManifest(string version)
        {
            try
            {
                versionPath = $"{rbxHost}/{version}-";
                log($"Fetching rbxPkgManifest for {version}@LIVE");

                using HttpClient client = new HttpClient();
                HttpResponseMessage response = await client.GetAsync($"{versionPath}rbxPkgManifest.txt");

                if (!response.IsSuccessStatusCode)
                {
                    log($"Failed to fetch manifest. Status: {response.StatusCode}", Color.FromRgb(255, 0, 0));
                    return null;
                }

                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                log($"Error fetching manifest: {ex.Message}", Color.FromRgb(255, 0, 0));
                return null;
            }
        }

        private async void downloadPackage(string packageName, Func<int> doneCallback)
        {
            string blobUrl = $"{versionPath}{packageName}";
            string versionFolderName = Path.GetFileName(versionPath.TrimEnd('-'));
            string baseRobloxPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Roblox", versionFolderName);
            string zipSavePath = Path.Combine(Path.GetTempPath(), packageName);

            await _downloadSemaphore.WaitAsync();
            try
            {
                log($"Downloading {packageName}...");

                using (HttpClient client = new HttpClient())
                {
                    byte[] data = await client.GetByteArrayAsync(blobUrl);
                    await File.WriteAllBytesAsync(zipSavePath, data);
                }

                log($"Extracting {packageName}...");

                string extractToSubPath = "";
                if (extractRoots.ContainsKey(packageName))
                {
                    extractToSubPath = extractRoots[packageName];
                }
                else
                {
                    log($"[WARN] No extract path defined for {packageName}, extracting to root.", Color.FromRgb(255, 255, 0));
                }

                string extractToPath = Path.Combine(baseRobloxPath, extractToSubPath);
                Directory.CreateDirectory(extractToPath);

                using (FileStream zipStream = new FileStream(zipSavePath, FileMode.Open))
                using (ZipArchive archive = new ZipArchive(zipStream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name))
                            continue;

                        string safeRelativePath = ForcePathInsideRoot(entry.FullName);
                        string destinationPath = Path.Combine(extractToPath, safeRelativePath);

                        string destinationDir = Path.GetDirectoryName(destinationPath);
                        if (!string.IsNullOrEmpty(destinationDir))
                        {
                            Directory.CreateDirectory(destinationDir);
                        }

                        entry.ExtractToFile(destinationPath, true);
                    }
                }

                File.Delete(zipSavePath);
                log($"Extracted {packageName} to {extractToSubPath}", Color.FromRgb(0, 255, 0));
            }
            catch (Exception ex)
            {
                log($"Failed {packageName}: {ex.Message}", Color.FromRgb(255, 0, 0));
            }
            finally
            {
                _downloadSemaphore.Release();
                doneCallback?.Invoke();
            }
        }

        private string ForcePathInsideRoot(string inputPath)
        {
            if (string.IsNullOrEmpty(inputPath))
                return string.Empty;

            inputPath = inputPath.Replace('\\', Path.DirectorySeparatorChar);
            inputPath = inputPath.Replace('/', Path.DirectorySeparatorChar);

            var parts = inputPath.Split(Path.DirectorySeparatorChar)
                                 .Where(p => !string.IsNullOrEmpty(p) && p != "." && p != "..")
                                 .ToList();

            for (int i = 0; i < parts.Count; i++)
            {
                string part = parts[i];
                foreach (char invalid in Path.GetInvalidFileNameChars())
                {
                    part = part.Replace(invalid, '_');
                }
                parts[i] = part.TrimStart(' ').TrimEnd(' ');
            }

            return string.Join(Path.DirectorySeparatorChar.ToString(), parts);
        }

        private int totalPackages;
        private int completedPackages = 0;

        private async void downloadRoblox(string manifest)
        {
            List<string> pkgManifestLines = manifest.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();

            if (pkgManifestLines[0] != "v0")
            {
                log($"Error: unknown rbxPkgManifest format; expected \"v0\", got \"{pkgManifestLines[0]}\"", Color.FromRgb(255, 0, 0));
                return;
            }

            var zipFiles = pkgManifestLines.Where(x => x.EndsWith(".zip")).ToList();
            if (zipFiles.Count == 0)
            {
                log("No ZIP files found in manifest.", Color.FromRgb(255, 0, 0));
                return;
            }

            string versionFolderName = Path.GetFileName(versionPath.TrimEnd('-'));
            string baseRobloxPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Roblox", versionFolderName);
            if (Path.Exists(baseRobloxPath))
            {
                try
                {
                    Directory.Delete(baseRobloxPath, true);
                }
                catch (Exception ex)
                {
                    log($"Failed to delete existing Roblox directory: {ex.Message}", Color.FromRgb(255, 0, 0));
                    return;
                }
            }

            string appSettingsPath = Path.Combine(baseRobloxPath, "AppSettings.xml");

            Directory.CreateDirectory(baseRobloxPath);

            string appSettingsContent = @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Settings>
	<ContentFolder>content</ContentFolder>
	<BaseUrl>http://www.roblox.com</BaseUrl>
</Settings>";

            await File.WriteAllTextAsync(appSettingsPath, appSettingsContent);
            log("Created AppSettings.xml", Color.FromRgb(0, 255, 255));

            totalPackages = zipFiles.Count;
            completedPackages = 0;

            Func<int> doneCallback = () =>
            {
                int current = Interlocked.Increment(ref completedPackages);
                Dispatcher.Invoke(() =>
                {
                    log($"[{current}/{totalPackages}] packages completed.");
                });

                if (current == totalPackages)
                {
                    sw.Stop();
                    log($"All downloads and extractions completed in {sw.Elapsed.TotalSeconds:F2} seconds", Color.FromRgb(0, 255, 0));

                    DoubleAnimation windowSizeAnim = new DoubleAnimation(420, 460, TimeSpan.FromMilliseconds(300));
                    this.BeginAnimation(HeightProperty, windowSizeAnim);
                    progressbar.IsIndeterminate = false;
                }
                return 0;
            };

            foreach (string zipFile in zipFiles)
            {
                downloadPackage(zipFile, doneCallback);
            }
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            log_panel.Document.Blocks.Clear();
            await GetVersionList();
            await GetExploitVersionList();
        }

        private void log_panel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
        }

        private void log_panel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = true;
        }

        private void target_change_button_Click(object sender, RoutedEventArgs e)
        {
            if (targetChangeWait) return;
            targetChangeWait = true;

            DoubleAnimation textHideAnim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
            DoubleAnimation textShowAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));

            textShowAnim.Completed += (s, a) =>
            {
                targetChangeWait = false;
            };

            textHideAnim.Completed += (s, a) =>
            {
                if (targetVersion == "latest")
                {
                    targetVersion = "previous";
                    target_change_button.Content = "Version: Previous";
                }
                else if (targetVersion == "previous")
                {
                    targetVersion = "Exploit";
                    target_change_button.Content = "Version: Exploit";
                    DoubleAnimation versionVisibleAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));
                    user_input.Visibility = Visibility.Visible;
                    user_input.BeginAnimation(OpacityProperty, versionVisibleAnim);
                }
                else if (targetVersion == "Exploit")
                {
                    targetVersion = "Hash";
                    target_change_button.Content = "Version: Hash";
                }
                else
                {
                    targetVersion = "latest";
                    target_change_button.Content = "Version: Latest";
                    DoubleAnimation versionHiddenAnim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
                    versionHiddenAnim.Completed += (s, a) =>
                    {
                        user_input.Visibility = Visibility.Hidden;
                    };
                    user_input.BeginAnimation(OpacityProperty, versionHiddenAnim);
                }
                targetChangeForeground.BeginAnimation(Brush.OpacityProperty, textShowAnim);
            };

            targetChangeForeground.BeginAnimation(Brush.OpacityProperty, textHideAnim);
        }

        private void user_input_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                var suitableItems = new List<string>();
                if (targetVersion == "Exploit" && exploitVersions != null)
                {
                    foreach (string expTitle in exploitVersions.Keys)
                    {
                        if (expTitle.StartsWith(sender.Text, StringComparison.OrdinalIgnoreCase))
                            suitableItems.Add(expTitle);
                    }
                }
                else if (targetVersion == "Hash" && versions != null)
                {
                    foreach (string version in versions)
                    {
                        if (version.Replace("version-", "").StartsWith(sender.Text, StringComparison.OrdinalIgnoreCase))
                            suitableItems.Add(version);
                    }
                }
                sender.ItemsSource = suitableItems.Count > 0 ? suitableItems : new[] { "No results found" };
            }
        }

        private async void download_button_Click(object sender, RoutedEventArgs e)
        {
            string version = null;

            if (targetVersion == "latest")
            {
                using HttpClient client = new HttpClient();
                client.DefaultRequestHeaders.Add("User-Agent", "WEAO-3PService");
                HttpResponseMessage response = await client.GetAsync("https://weao.xyz/api/versions/current");
                string responseBody = await response.Content.ReadAsStringAsync();
                weaoResponse resp = JsonConvert.DeserializeObject<weaoResponse>(responseBody);
                version = resp?.Windows;
            }
            else if (targetVersion == "previous")
            {
                using HttpClient client = new HttpClient();
                client.DefaultRequestHeaders.Add("User-Agent", "WEAO-3PService");
                HttpResponseMessage response = await client.GetAsync("https://weao.xyz/api/versions/past");
                string responseBody = await response.Content.ReadAsStringAsync();
                weaoResponse resp = JsonConvert.DeserializeObject<weaoResponse>(responseBody);
                version = resp?.Windows;
            }
            else if (targetVersion == "Exploit")
            {
                version = exploitVersions[user_input.Text];
            }
            else
            {
                version = user_input.Text;
            }

            if (string.IsNullOrWhiteSpace(version))
            {
                log("Version is empty or invalid.", Color.FromRgb(255, 0, 0));
                return;
            }

            string manifest = await fetchManifest(version);
            if (manifest != null)
            {
                sw = Stopwatch.StartNew();
                DoubleAnimation windowSizeAnim = new DoubleAnimation(460, 420, TimeSpan.FromMilliseconds(300));
                this.BeginAnimation(HeightProperty, windowSizeAnim);
                progressbar.IsIndeterminate = true;
                downloadRoblox(manifest);               
            }
        }
    }

    public class VersionInfo
    {
        public string version { get; set; }
        public List<string> luau { get; set; }
        public string binary { get; set; }
        public int timestamp { get; set; }
    }

    public class ExploitInfo
    {
        public string title { get; set; }
        public string rbxversion { get; set; }
        public string platform { get; set; }
    }

    public class weaoResponse
    {
        public string Windows { get; set; }
        public string WindowsDate { get; set; }
        public string Mac { get; set; }
        public string MacDate { get; set; }
    }
}