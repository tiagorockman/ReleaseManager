using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using ReleaseManager.Models;

namespace ReleaseManager.Services
{
    public class ConfigAutofillService
    {
        public AutofillResult AutofillFromProjectRoot(string projectRootPath, AppSettings currentSettings)
        {
            if (string.IsNullOrWhiteSpace(projectRootPath))
            {
                throw new ArgumentException("A project root path is required.", nameof(projectRootPath));
            }

            if (!Directory.Exists(projectRootPath))
            {
                throw new DirectoryNotFoundException($"The selected project root was not found: {projectRootPath}");
            }

            var result = new AutofillResult
            {
                SourceFilePath = projectRootPath,
                Settings = CloneSettings(currentSettings)
            };

            ApplyIfPresent(result, nameof(AppSettings.ProjectRootPath), projectRootPath, value => result.Settings.ProjectRootPath = value);

            var propsPath = FindFile(projectRootPath, "Directory.Build.props");
            if (!string.IsNullOrWhiteSpace(propsPath))
            {
                ApplyDirectoryBuildProps(propsPath, result);
                result.Sources.Add(Path.GetFileName(propsPath));
            }

            var manifestPath = FindFile(projectRootPath, "Package.appxmanifest");
            if (!string.IsNullOrWhiteSpace(manifestPath))
            {
                ApplyAppxManifest(manifestPath, result);
                result.Sources.Add(Path.GetFileName(manifestPath));
            }

            var msixSettingsPath = FindFile(projectRootPath, "msix.settings.json");
            if (!string.IsNullOrWhiteSpace(msixSettingsPath))
            {
                ApplyMsixSettings(msixSettingsPath, result);
                result.Sources.Add(Path.GetFileName(msixSettingsPath));
            }

            ApplyGitRemote(projectRootPath, result);

            return result;
        }

        public AutofillResult AutofillFromFile(string filePath, AppSettings currentSettings)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("A file path is required.", nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("The selected file could not be found.", filePath);
            }

            var result = new AutofillResult
            {
                SourceFilePath = filePath,
                Settings = CloneSettings(currentSettings),
                Sources = new List<string> { Path.GetFileName(filePath) }
            };

            var extension = Path.GetExtension(filePath);
            var fileName = Path.GetFileName(filePath);

            if (fileName.Equals("Package.appxmanifest", StringComparison.OrdinalIgnoreCase))
            {
                ApplyAppxManifest(filePath, result);
            }
            else if (fileName.Equals("msix.settings.json", StringComparison.OrdinalIgnoreCase))
            {
                ApplyMsixSettings(filePath, result);
            }
            else if (fileName.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".props", StringComparison.OrdinalIgnoreCase))
            {
                ApplyDirectoryBuildProps(filePath, result);
            }
            else
            {
                throw new InvalidOperationException("Unsupported file type. Select Package.appxmanifest, msix.settings.json, or Directory.Build.props.");
            }

            var inferredRoot = InferProjectRoot(filePath);
            ApplyIfPresent(result, nameof(AppSettings.ProjectRootPath), inferredRoot, value => result.Settings.ProjectRootPath = value);

            return result;
        }

        private static AppSettings CloneSettings(AppSettings settings)
        {
            return new AppSettings
            {
                ProjectRootPath = settings.ProjectRootPath,
                Owner = settings.Owner,
                Repo = settings.Repo,
                GitHubToken = settings.GitHubToken,
                PackageName = settings.PackageName,
                Publisher = settings.Publisher,
                MainExecutable = settings.MainExecutable,
                Architecture = settings.Architecture
            };
        }

        private static void ApplyGitRemote(string projectRootPath, AutofillResult result)
        {
            var gitConfigPath = FindGitConfigPath(projectRootPath);
            if (!File.Exists(gitConfigPath))
            {
                return;
            }

            var content = File.ReadAllText(gitConfigPath);
            var match = System.Text.RegularExpressions.Regex.Match(
                content,
                @"url\s*=\s*(?:https://github\.com/|git@github\.com:)([^/\s]+)/([^/\s]+?)(?:\.git)?\s*$",
                System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (!match.Success)
            {
                return;
            }

            ApplyIfPresent(result, nameof(AppSettings.Owner), match.Groups[1].Value, value => result.Settings.Owner = value);
            ApplyIfPresent(result, nameof(AppSettings.Repo), match.Groups[2].Value, value => result.Settings.Repo = value);

            if (!result.Sources.Contains(".git/config"))
            {
                result.Sources.Add(".git/config");
            }
        }

        private static string FindGitConfigPath(string projectRootPath)
        {
            var directPath = Path.Combine(projectRootPath, ".git", "config");
            if (File.Exists(directPath))
            {
                return directPath;
            }

            var parentDirectory = Directory.GetParent(projectRootPath);
            if (parentDirectory == null)
            {
                return string.Empty;
            }

            var parentPath = Path.Combine(parentDirectory.FullName, ".git", "config");
            return File.Exists(parentPath) ? parentPath : string.Empty;
        }

        private static void ApplyAppxManifest(string filePath, AutofillResult result)
        {
            var document = XDocument.Load(filePath);
            var identity = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Identity");
            var application = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Application");

            ApplyIfPresent(result, nameof(AppSettings.PackageName), identity?.Attribute("Name")?.Value, value => result.Settings.PackageName = value);
            ApplyIfPresent(result, nameof(AppSettings.Publisher), identity?.Attribute("Publisher")?.Value, value => result.Settings.Publisher = value);
            ApplyIfPresent(result, nameof(AppSettings.Architecture), NormalizeArchitecture(identity?.Attribute("ProcessorArchitecture")?.Value), value => result.Settings.Architecture = value);
            ApplyIfPresent(result, nameof(AppSettings.MainExecutable), NormalizeExecutable(application?.Attribute("Executable")?.Value), value => result.Settings.MainExecutable = value);
            ApplyVersion(result, identity?.Attribute("Version")?.Value);
        }

        private static void ApplyDirectoryBuildProps(string filePath, AutofillResult result)
        {
            var document = XDocument.Load(filePath);
            var properties = document.Descendants().Where(element => !element.HasElements).ToList();

            ApplyIfPresent(result, nameof(AppSettings.PackageName), GetPropertyValue(properties, "PackageName", "PackageId", "ApplicationId"), value => result.Settings.PackageName = value);
            ApplyIfPresent(result, nameof(AppSettings.Publisher), GetPropertyValue(properties, "Publisher", "PackagePublisher", "IdentityPublisher"), value => result.Settings.Publisher = value);
            ApplyIfPresent(result, nameof(AppSettings.MainExecutable), NormalizeExecutable(GetPropertyValue(properties, "MainExecutable", "ExecutableName", "TargetFileName")), value => result.Settings.MainExecutable = value);
            ApplyIfPresent(result, nameof(AppSettings.Architecture), NormalizeArchitecture(GetPropertyValue(properties, "PlatformTarget", "RuntimeIdentifier", "Platforms")), value => result.Settings.Architecture = value);
            ApplyVersion(result, GetPropertyValue(properties, "VersionPrefix", "Version", "ApplicationDisplayVersion"));
        }

        private static void ApplyMsixSettings(string filePath, AutofillResult result)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = document.RootElement;

            ApplyIfPresent(result, nameof(AppSettings.PackageName), FindString(root, "packageName", "packageId", "identityName", "name"), value => result.Settings.PackageName = value);
            ApplyIfPresent(result, nameof(AppSettings.Publisher), FindString(root, "publisher", "identityPublisher"), value => result.Settings.Publisher = value);
            ApplyIfPresent(result, nameof(AppSettings.MainExecutable), NormalizeExecutable(FindString(root, "mainExecutable", "executable", "applicationExecutable", "targetExecutable")), value => result.Settings.MainExecutable = value);
            ApplyIfPresent(result, nameof(AppSettings.Architecture), NormalizeArchitecture(FindString(root, "architecture", "platform", "platformTarget", "processorArchitecture", "runtimeIdentifier")), value => result.Settings.Architecture = value);
            ApplyVersion(result, FindString(root, "version", "versionPrefix", "packageVersion", "applicationVersion"));
        }

        private static string GetPropertyValue(IEnumerable<XElement> properties, params string[] names)
        {
            foreach (var name in names)
            {
                var match = properties.FirstOrDefault(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
                var value = match?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            return string.Empty;
        }

        private static string FindString(JsonElement element, params string[] names)
        {
            foreach (var name in names)
            {
                if (TryFindString(element, name, out var value))
                {
                    return value;
                }
            }

            return string.Empty;
        }

        private static bool TryFindString(JsonElement element, string name, out string value)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                        property.Value.ValueKind == JsonValueKind.String)
                    {
                        value = property.Value.GetString() ?? string.Empty;
                        return !string.IsNullOrWhiteSpace(value);
                    }

                    if (TryFindString(property.Value, name, out value))
                    {
                        return true;
                    }
                }
            }

            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    if (TryFindString(item, name, out value))
                    {
                        return true;
                    }
                }
            }

            value = string.Empty;
            return false;
        }

        private static void ApplyVersion(AutofillResult result, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                result.Version = value.Trim();
                AddAppliedField(result, "Version");
            }
        }

        private static void ApplyIfPresent(AutofillResult result, string fieldName, string value, Action<string> applyAction)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                applyAction(value.Trim());
                AddAppliedField(result, fieldName);
            }
        }

        private static void AddAppliedField(AutofillResult result, string fieldName)
        {
            if (!result.AppliedFields.Contains(fieldName))
            {
                result.AppliedFields.Add(fieldName);
            }
        }

        private static string NormalizeExecutable(string executable)
        {
            if (string.IsNullOrWhiteSpace(executable))
            {
                return string.Empty;
            }

            return Path.GetFileName(executable.Trim());
        }

        private static string NormalizeArchitecture(string architecture)
        {
            if (string.IsNullOrWhiteSpace(architecture))
            {
                return string.Empty;
            }

            var normalized = architecture.Trim().ToLowerInvariant();
            if (normalized.Contains("arm64"))
            {
                return "arm64";
            }

            if (normalized.Contains("x86"))
            {
                return "x86";
            }

            if (normalized.Contains("x64") || normalized.Contains("win64") || normalized.Contains("amd64"))
            {
                return "x64";
            }

            return architecture.Trim();
        }

        private static string InferProjectRoot(string filePath)
        {
            var currentDirectory = new DirectoryInfo(Path.GetDirectoryName(filePath) ?? string.Empty);
            while (currentDirectory != null)
            {
                if (File.Exists(Path.Combine(currentDirectory.FullName, "Directory.Build.props")) ||
                    currentDirectory.GetFiles("*.sln").Any() ||
                    currentDirectory.GetFiles("*.csproj").Any())
                {
                    return currentDirectory.FullName;
                }

                currentDirectory = currentDirectory.Parent;
            }

            return Path.GetDirectoryName(filePath) ?? string.Empty;
        }

        private static string FindFile(string projectRootPath, string fileName)
        {
            var directPath = Path.Combine(projectRootPath, fileName);
            if (File.Exists(directPath))
            {
                return directPath;
            }

            return Directory
                .EnumerateFiles(projectRootPath, fileName, SearchOption.AllDirectories)
                .FirstOrDefault() ?? string.Empty;
        }
    }
}
