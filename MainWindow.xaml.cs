using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AdonisUI.Controls;
using ReleaseManager.Models;
using ReleaseManager.Services;

namespace ReleaseManager
{
    public partial class MainWindow : AdonisWindow
    {
        private readonly SettingsService _settingsService;
        private readonly BuildService _buildService;
        private readonly GitHubService _gitHubService;
        private readonly ConfigAutofillService _configAutofillService;
        private AppSettings _currentSettings;

        public MainWindow()
        {
            InitializeComponent();
            _settingsService = new SettingsService();
            _buildService = new BuildService();
            _gitHubService = new GitHubService();
            _configAutofillService = new ConfigAutofillService();

            LoadSettings();
        }

        private void LoadSettings()
        {
            _currentSettings = _settingsService.LoadSettings();
            ProjectRootPathTextBox.Text = _currentSettings.ProjectRootPath;
            OwnerTextBox.Text = _currentSettings.Owner;
            RepoTextBox.Text = _currentSettings.Repo;
            GitHubTokenPasswordBox.Password = _currentSettings.GitHubToken ?? string.Empty;
            PackageCertificatePasswordBox.Password = _currentSettings.PackageCertificatePassword ?? string.Empty;
            PackageNameTextBox.Text = _currentSettings.PackageName;
            PublisherTextBox.Text = _currentSettings.Publisher;
            MainExecutableTextBox.Text = _currentSettings.MainExecutable;

            if (!TrySelectArchitecture(_currentSettings.Architecture))
            {
                ArchitectureComboBox.SelectedIndex = 0;
            }

            DetectVersion();
        }

        private void BrowseProjectPath_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Select Project Root Path"
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                ProjectRootPathTextBox.Text = dialog.SelectedPath;
                TryAutofillFromProjectRoot(dialog.SelectedPath);
            }
        }

        private void AutofillFromFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select a configuration file to autofill settings",
                Filter = "Supported files|Package.appxmanifest;msix.settings.json;Directory.Build.props;*.props|Appx Manifest|Package.appxmanifest|MSIX Settings|msix.settings.json|Directory.Build.props|Directory.Build.props|MSBuild Props|*.props",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var result = _configAutofillService.AutofillFromFile(dialog.FileName, CollectCurrentSettingsFromForm());

                ApplySettingsToForm(result.Settings);
                if (!string.IsNullOrWhiteSpace(result.Version))
                {
                    CurrentVersionTextBlock.Text = result.Version;
                    HeroVersionTextBlock.Text = $"v{result.Version}";
                    CurrentVersionTextBlock.Foreground = System.Windows.Media.Brushes.Green;
                }
                else
                {
                    DetectVersion();
                }

                if (result.AppliedFields.Count == 0)
                {
                    LogOutput($"[WARN] No matching values were found in {System.IO.Path.GetFileName(result.SourceFilePath)}.", System.Windows.Media.Brushes.Goldenrod);
                    return;
                }

                LogOutput($"[OK] Autofilled {string.Join(", ", result.AppliedFields)} from {System.IO.Path.GetFileName(result.SourceFilePath)}.", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                LogOutput($"[ERROR] Failed to autofill settings: {ex.Message}", System.Windows.Media.Brushes.Red);
            }
        }

        private void DetectVersion()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(ProjectRootPathTextBox.Text))
                {
                    CurrentVersionTextBlock.Text = "Not detected (no path selected)";
                    HeroVersionTextBlock.Text = "--";
                    return;
                }

                var version = _buildService.DetectVersionFromDirectoryBuildProps(ProjectRootPathTextBox.Text);
                if (!string.IsNullOrEmpty(version))
                {
                    CurrentVersionTextBlock.Text = version;
                    HeroVersionTextBlock.Text = $"v{version}";
                    CurrentVersionTextBlock.Foreground = System.Windows.Media.Brushes.Green;
                }
                else
                {
                    CurrentVersionTextBlock.Text = "Not detected (Directory.Build.props not found)";
                    HeroVersionTextBlock.Text = "--";
                    CurrentVersionTextBlock.Foreground = System.Windows.Media.Brushes.Red;
                }
            }
            catch (Exception ex)
            {
                CurrentVersionTextBlock.Text = $"Error: {ex.Message}";
                HeroVersionTextBlock.Text = "--";
                CurrentVersionTextBlock.Foreground = System.Windows.Media.Brushes.Red;
            }
        }

        private void TryAutofillFromProjectRoot(string projectRootPath)
        {
            try
            {
                var result = _configAutofillService.AutofillFromProjectRoot(projectRootPath, CollectCurrentSettingsFromForm());
                ApplySettingsToForm(result.Settings);

                if (!string.IsNullOrWhiteSpace(result.Version))
                {
                    CurrentVersionTextBlock.Text = result.Version;
                    HeroVersionTextBlock.Text = $"v{result.Version}";
                    CurrentVersionTextBlock.Foreground = System.Windows.Media.Brushes.Green;
                }
                else
                {
                    DetectVersion();
                }

                if (result.AppliedFields.Count == 0)
                {
                    LogOutput("[WARN] Project root selected, but no configuration values were detected automatically.", System.Windows.Media.Brushes.Goldenrod);
                    return;
                }

                var sources = result.Sources.Count > 0 ? string.Join(", ", result.Sources) : "project files";
                LogOutput($"[OK] Autofilled {string.Join(", ", result.AppliedFields)} from {sources}.", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                DetectVersion();
                LogOutput($"[WARN] Root path selected, but auto-detection failed: {ex.Message}", System.Windows.Media.Brushes.Goldenrod);
            }
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _currentSettings = CollectCurrentSettingsFromForm();

                _settingsService.SaveSettings(_currentSettings);
                LogOutput("[OK] Settings saved successfully.", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                LogOutput($"[ERROR] Error saving settings: {ex.Message}", System.Windows.Media.Brushes.Red);
            }
        }

        private async void CreateRelease_Click(object sender, RoutedEventArgs e)
        {
            if (!ValidateSettings())
            {
                return;
            }

            try
            {
                MainTabControl.SelectedItem = BuildOutputTab;
                LogOutput("=== Starting Full Release Process ===\n");
                await ExecuteReleaseSteps();
                LogOutput("\n[OK] Release process completed.", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                LogOutput($"\n[ERROR] Release process failed: {ex.Message}", System.Windows.Media.Brushes.Red);
            }
        }

        private void StepByStep_Click(object sender, RoutedEventArgs e)
        {
            System.Windows.MessageBox.Show(
                "Step-by-Step mode coming soon!\n\nThis will allow you to execute each step individually and pause/review before proceeding.",
                "Feature Coming Soon",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
        }

        private async Task ExecuteReleaseSteps()
        {
            var version = _buildService.DetectVersionFromDirectoryBuildProps(_currentSettings.ProjectRootPath);
            if (string.IsNullOrEmpty(version))
            {
                throw new Exception("Could not detect version from Directory.Build.props");
            }

            var tagCreated = false;
            var tagPushed = false;

            try
            {
                if (RestoreDependenciesCheckBox.IsChecked == true)
                {
                    LogOutput("Step 1: Restoring dependencies...");
                    await _buildService.RestoreDependencies(_currentSettings.ProjectRootPath, (msg, color) => LogOutput(msg, color));
                    LogOutput("[OK] Dependencies restored\n");
                }

                if (BuildMsixCheckBox.IsChecked == true)
                {
                    LogOutput("Step 2: Building MSIX package...");
                    await _buildService.BuildMsixPackage(
                        _currentSettings.ProjectRootPath,
                        _currentSettings.Architecture,
                        _currentSettings.PackageCertificatePassword,
                        (msg, color) => LogOutput(msg, color));
                    LogOutput("[OK] MSIX package built\n");
                }

                if (GenerateAppInstallerCheckBox.IsChecked == true)
                {
                    LogOutput("Step 3: Generating App Installer file...");
                    var bundlePath = _buildService.FindLatestMsixBundle(_currentSettings.ProjectRootPath, version);
                    if (string.IsNullOrWhiteSpace(bundlePath))
                    {
                        throw new Exception($"Could not find MSIX bundle for version {version} in AppPackages output");
                    }

                    var bundleFileName = System.IO.Path.GetFileName(bundlePath);
                    LogOutput($"Detected MSIX bundle: {bundleFileName}");
                    var mainPackageUri = $"https://github.com/{_currentSettings.Owner}/{_currentSettings.Repo}/releases/download/v{version}/{bundleFileName}";
                    await _buildService.GenerateAppInstaller(
                        _currentSettings.ProjectRootPath,
                        version,
                        _currentSettings.PackageName,
                        _currentSettings.Publisher,
                        mainPackageUri,
                        _currentSettings.MainExecutable,
                        (msg, color) => LogOutput(msg, color));
                    LogOutput("[OK] App Installer generated\n");
                }

                if (CreateGitTagCheckBox.IsChecked == true || PushToGitHubCheckBox.IsChecked == true)
                {
                    LogOutput("Step 4: Git operations...");
                    await _buildService.CreateAndPushGitTag(
                        _currentSettings.ProjectRootPath,
                        version,
                        PushToGitHubCheckBox.IsChecked == true,
                        (msg, color) => LogOutput(msg, color));
                    tagCreated = true;
                    tagPushed = PushToGitHubCheckBox.IsChecked == true;
                    LogOutput("[OK] Git tag created/pushed\n");
                }

                if (CreateGitHubReleaseCheckBox.IsChecked == true)
                {
                    LogOutput("Step 5: Creating GitHub release...");
                    await _gitHubService.CreateGitHubRelease(
                        _currentSettings.Owner,
                        _currentSettings.Repo,
                        _currentSettings.GitHubToken,
                        version,
                        ReleaseNotesTextBox.Text,
                        _currentSettings.ProjectRootPath,
                        (msg, color) => LogOutput(msg, color));
                    LogOutput("[OK] GitHub release created\n");
                }
            }
            catch
            {
                if (tagCreated)
                {
                    try
                    {
                        LogOutput("Rollback: removing created git tag...");
                        await _buildService.RemoveGitTag(
                            _currentSettings.ProjectRootPath,
                            version,
                            tagPushed,
                            (msg, color) => LogOutput(msg, color));
                        LogOutput("[OK] Created git tag removed during rollback\n");
                    }
                    catch (Exception rollbackEx)
                    {
                        LogOutput($"[WARN] Failed to rollback git tag: {rollbackEx.Message}", System.Windows.Media.Brushes.Orange);
                    }
                }

                throw;
            }
        }

        private bool ValidateSettings()
        {
            _currentSettings = CollectCurrentSettingsFromForm();

            if (string.IsNullOrWhiteSpace(_currentSettings.ProjectRootPath))
            {
                LogOutput("[ERROR] Project root path not configured", System.Windows.Media.Brushes.Red);
                return false;
            }

            if (string.IsNullOrWhiteSpace(_currentSettings.Owner) || string.IsNullOrWhiteSpace(_currentSettings.Repo))
            {
                LogOutput("[ERROR] GitHub owner and repo must be configured", System.Windows.Media.Brushes.Red);
                return false;
            }

            return true;
        }

        private void LogOutput(string message, System.Windows.Media.Brush? color = null)
        {
            Dispatcher.Invoke(() =>
            {
                OutputTextBox.AppendText(message + "\n");
                OutputTextBox.ScrollToEnd();
            });
        }

        private void ClearOutput_Click(object sender, RoutedEventArgs e)
        {
            OutputTextBox.Clear();
        }

        private void CopyOutput_Click(object sender, RoutedEventArgs e)
        {
            Clipboard.SetText(OutputTextBox.Text);
            LogOutput("[OK] Output copied to clipboard", System.Windows.Media.Brushes.Green);
        }

        private AppSettings CollectCurrentSettingsFromForm()
        {
            return new AppSettings
            {
                ProjectRootPath = ProjectRootPathTextBox.Text,
                Owner = OwnerTextBox.Text,
                Repo = RepoTextBox.Text,
                GitHubToken = GitHubTokenPasswordBox.Password,
                PackageCertificatePassword = PackageCertificatePasswordBox.Password,
                PackageName = PackageNameTextBox.Text,
                Publisher = PublisherTextBox.Text,
                MainExecutable = MainExecutableTextBox.Text,
                Architecture = (ArchitectureComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "x64"
            };
        }

        private void ApplySettingsToForm(AppSettings settings)
        {
            ProjectRootPathTextBox.Text = settings.ProjectRootPath;
            OwnerTextBox.Text = settings.Owner;
            RepoTextBox.Text = settings.Repo;
            GitHubTokenPasswordBox.Password = settings.GitHubToken ?? string.Empty;
            PackageCertificatePasswordBox.Password = settings.PackageCertificatePassword ?? string.Empty;
            PackageNameTextBox.Text = settings.PackageName;
            PublisherTextBox.Text = settings.Publisher;
            MainExecutableTextBox.Text = settings.MainExecutable;

            if (!TrySelectArchitecture(settings.Architecture))
            {
                ArchitectureComboBox.SelectedIndex = 0;
            }

            _currentSettings = settings;
        }

        private bool TrySelectArchitecture(string? architecture)
        {
            if (string.IsNullOrWhiteSpace(architecture))
            {
                return false;
            }

            for (var index = 0; index < ArchitectureComboBox.Items.Count; index++)
            {
                if (ArchitectureComboBox.Items[index] is ComboBoxItem item &&
                    string.Equals(item.Content?.ToString(), architecture, StringComparison.OrdinalIgnoreCase))
                {
                    ArchitectureComboBox.SelectedIndex = index;
                    return true;
                }
            }

            return false;
        }
    }
}
